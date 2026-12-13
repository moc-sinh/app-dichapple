using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// One WebSocket, used the way the phones use OkHttp's: it opens at once, messages are queued in order
/// and sent as soon as it is connected (sound said while it connects is not lost), and what it says is
/// handed to the meeting's thread (`post`). The queue holds 16 MB at most, as OkHttp's: a connection
/// that cannot keep up that far is a dropped one.
/// </summary>
public sealed class SocketLink
{
	/// <summary>Opens a socket to `url` with `bearer` as its Authorization; throws `Refused` with the HTTP status when the server refuses.</summary>
	public delegate Task<WebSocket> Connector(Uri url, string bearer, CancellationToken cancel);

	/// <summary>The server refused the connection (a wrong key, no credit…).</summary>
	public sealed class Refused(int status) : Exception("HTTP " + status)
	{
		public int Status { get; } = status;
	}

	private const long MaxQueued = 16L * 1024 * 1024;
	private const int MaxMessage = 4 * 1024 * 1024;

	public static readonly Connector Default = async (url, bearer, cancel) =>
	{
		var socket = new ClientWebSocket();
		try
		{
			socket.Options.CollectHttpResponseDetails = true;
			socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
			socket.Options.SetRequestHeader("Authorization", "Bearer " + bearer.Trim());
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			limit.CancelAfter(TimeSpan.FromSeconds(15));
			await socket.ConnectAsync(url, limit.Token).ConfigureAwait(false);
			return socket;
		}
		catch (WebSocketException) when ((int)socket.HttpStatusCode >= 400)
		{
			int status = (int)socket.HttpStatusCode;
			socket.Dispose();
			throw new Refused(status);
		}
		catch
		{
			socket.Dispose();
			throw;
		}
	};

	private readonly Action<Action> _post;
	private readonly Channel<(WebSocketMessageType Type, byte[] Bytes)> _outgoing =
		Channel.CreateUnbounded<(WebSocketMessageType, byte[])>(new UnboundedChannelOptions { SingleReader = true });
	private readonly CancellationTokenSource _life = new();
	private long _queued;
	private int _ended;
	private TimeSpan _grace;
	private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private volatile bool _canceled;
	private volatile string? _failure;

	/// <summary>`post` runs an action on the meeting's thread.</summary>
	public SocketLink(Action<Action> post) => _post = post;

	/// <summary>A text message from the server, on the meeting's thread.</summary>
	public Action<string>? OnText { get; set; }

	/// <summary>
	/// The socket is gone, on the meeting's thread, once: `status` is the HTTP status of a refused
	/// connection, 0 for a network failure, null when it was closed (by the server, or on purpose);
	/// `message` says why. Not called after `Cancel`.
	/// </summary>
	public Action<int?, string>? OnEnded { get; set; }

	public void Open(Uri url, string bearer, Connector connect) => _ = Task.Run(() => RunAsync(url, bearer, connect));

	public void SendText(string text) => Enqueue(WebSocketMessageType.Text, Encoding.UTF8.GetBytes(text));

	/// <summary>A copy is queued (as OkHttp's ByteString): the caller may use its array again.</summary>
	public void SendBinary(byte[] data) => Enqueue(WebSocketMessageType.Binary, (byte[])data.Clone());

	/// <summary>What is queued is sent; the socket closes `grace` later (the server still answers meanwhile).</summary>
	public void Close(TimeSpan grace)
	{
		_grace = grace;
		_outgoing.Writer.TryComplete();
	}

	/// <summary>The service confirmed its final response: complete the closing handshake immediately.</summary>
	public void Finish()
	{
		_finished.TrySetResult();
		Close(TimeSpan.Zero);
	}

	/// <summary>Drops the socket now: nothing more is sent or reported.</summary>
	public void Cancel()
	{
		_canceled = true;
		Stop();
	}

	private void Stop()
	{
		_outgoing.Writer.TryComplete();
		try { _life.Cancel(); } catch (ObjectDisposedException) { }
	}

	private void Enqueue(WebSocketMessageType type, byte[] bytes)
	{
		if (_canceled || _failure != null) return;
		if (Interlocked.Add(ref _queued, bytes.Length) > MaxQueued)
		{
			_failure = "Đường truyền quá chậm, kết nối bị ngắt.";
			Stop();
			return;
		}
		_outgoing.Writer.TryWrite((type, bytes));
	}

	private void End(int? status, string message)
	{
		if (_canceled || Interlocked.Exchange(ref _ended, 1) != 0) return;
		_post(() =>
		{
			if (!_canceled) OnEnded?.Invoke(status, message);
		});
	}

	private async Task RunAsync(Uri url, string bearer, Connector connect)
	{
		CancellationToken cancel = _life.Token;
		WebSocket? socket = null;
		Task? send = null;
		Task? receive = null;
		try
		{
			socket = await connect(url, bearer, cancel).ConfigureAwait(false);
			receive = ReceiveAsync(socket, cancel);
			send = SendAsync(socket, receive, cancel);
			Task first = await Task.WhenAny(receive, send).ConfigureAwait(false);
			await first.ConfigureAwait(false);
			await receive.ConfigureAwait(false);
			End(_failure == null ? null : 0, _failure ?? socket.CloseStatusDescription ?? "");
		}
		catch (Refused refused)
		{
			End(refused.Status, "");
		}
		catch (ClosedOnPurpose)
		{
			End(null, "");
		}
		catch (Exception error) when (!_canceled)
		{
			End(0, _failure ?? (error is WebSocketException or IOException or OperationCanceledException
				? "Mất kết nối mạng." : error.Message));
		}
		catch
		{
			// Canceled on purpose: nothing to report.
		}
		finally
		{
			try { _life.Cancel(); } catch (ObjectDisposedException) { }
			if (send != null) { try { await send.ConfigureAwait(false); } catch { } }
			if (receive != null) { try { await receive.ConfigureAwait(false); } catch { } }
			if (socket != null)
			{
				// The server closed first: its close is answered (nothing else is being sent by now).
				if (socket.State == WebSocketState.CloseReceived)
				{
					using var reply = new CancellationTokenSource(TimeSpan.FromSeconds(1));
					try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, reply.Token).ConfigureAwait(false); }
					catch { }
				}
				socket.Abort();
				socket.Dispose();
			}
			_life.Dispose();
		}
	}

	/// <summary>Sends what is queued, in order; once closed, waits the grace, then the closing handshake.</summary>
	private async Task SendAsync(WebSocket socket, Task receive, CancellationToken cancel)
	{
		while (await _outgoing.Reader.WaitToReadAsync(cancel).ConfigureAwait(false))
		{
			while (_outgoing.Reader.TryRead(out var frame))
			{
				await socket.SendAsync(frame.Bytes, frame.Type, endOfMessage: true, cancel).ConfigureAwait(false);
				Interlocked.Add(ref _queued, -frame.Bytes.Length);
			}
		}
		if (_canceled || _failure != null) throw new OperationCanceledException(cancel);
		// The server may still be answering what it was sent last: its last words come in meanwhile.
		await Task.WhenAny(receive, _finished.Task, Task.Delay(_grace, cancel)).ConfigureAwait(false);
		if (receive.IsCompleted) return;
		using var close = new CancellationTokenSource(TimeSpan.FromSeconds(1));
		try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, close.Token).ConfigureAwait(false); }
		catch { }
		await Task.WhenAny(receive, Task.Delay(1000, cancel)).ConfigureAwait(false);
		if (!receive.IsCompleted) throw new ClosedOnPurpose();
	}

	/// <summary>Closed by the app and not answered by the server in time: closed all the same.</summary>
	private sealed class ClosedOnPurpose : Exception
	{
	}

	private async Task ReceiveAsync(WebSocket socket, CancellationToken cancel)
	{
		byte[] packet = new byte[16 * 1024];
		using var message = new MemoryStream();
		while (true)
		{
			ValueWebSocketReceiveResult read = await socket.ReceiveAsync(packet.AsMemory(), cancel).ConfigureAwait(false);
			if (read.MessageType == WebSocketMessageType.Close) return;
			if (message.Length + read.Count > MaxMessage) throw new IOException("Dữ liệu trả về quá lớn.");
			message.Write(packet, 0, read.Count);
			if (!read.EndOfMessage) continue;
			string text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
			message.SetLength(0);
			if (_canceled) return;
			_post(() =>
			{
				if (!_canceled) OnText?.Invoke(text);
			});
		}
	}
}
