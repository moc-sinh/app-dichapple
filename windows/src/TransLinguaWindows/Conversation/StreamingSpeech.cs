using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

public interface IStreamingSpeech : IAsyncDisposable
{
	/// <summary>Events arrive in wire order on a background thread. Observers must return promptly.</summary>
	event Action<StreamingSpeechEvent>? EventReceived;

	Task StartAsync(CancellationToken cancellationToken = default);

	/// <summary>Enqueues owned 24 kHz mono PCM16. Throws if the session has stopped or the queue is full.</summary>
	Task SendAsync(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken = default);

	Task FinalizeAsync(CancellationToken cancellationToken = default);

	/// <summary>Stops accepting audio and drains the service's final events. Cancellation aborts the socket.</summary>
	Task StopAsync(CancellationToken cancellationToken = default);
}

public abstract record StreamingSpeechEvent
{
	public sealed record Ready : StreamingSpeechEvent;
	public sealed record Source(string Text) : StreamingSpeechEvent;
	public sealed record Target(string Text) : StreamingSpeechEvent;
	public sealed record Audio(byte[] Pcm) : StreamingSpeechEvent;
	public sealed record Tokens(IReadOnlyList<SonioxToken> Items) : StreamingSpeechEvent;
	public sealed record Processed(int FinalMs, int TotalMs) : StreamingSpeechEvent;
	public sealed record Finished : StreamingSpeechEvent;
	public sealed record Failed(string Code, string Message) : StreamingSpeechEvent;
	public sealed record Closed : StreamingSpeechEvent;
}

/// <summary>Owns one socket, with one writer, one reader and a bounded queue between the app and the writer.</summary>
public abstract class StreamingSocketSession : IStreamingSpeech
{
	private const int MaxAudioBytes = Pcm.Rate * sizeof(short);
	private const int MaxMessageBytes = 1024 * 1024;
	private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(15);
	private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(8);
	private readonly object gate = new();
	private readonly Func<CancellationToken, Task<WebSocket>> connect;
	private readonly CancellationTokenSource lifetime = new();
	private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly Channel<Frame> outgoing = Channel.CreateBounded<Frame>(
		new BoundedChannelOptions(16) { SingleReader = true });
	private Task? run;
	private Task? disposal;
	private bool stopping;
	private bool aborted;

	private protected readonly record struct Frame(WebSocketMessageType Type, byte[] Bytes)
	{
		public static Frame Text(string text) => new(WebSocketMessageType.Text, Encoding.UTF8.GetBytes(text));
	}

	private sealed class ServiceFailure(StreamingSpeechEvent.Failed failure) : Exception(failure.Message)
	{
		public StreamingSpeechEvent.Failed Event { get; } = failure;
	}

	private sealed class UpgradeFailure(int statusCode) : Exception
	{
		public int StatusCode { get; } = statusCode;
	}

	private protected StreamingSocketSession(Func<CancellationToken, Task<WebSocket>> connect) => this.connect = connect;

	public event Action<StreamingSpeechEvent>? EventReceived;

	private protected abstract Frame Configuration { get; }
	private protected abstract Frame EndMessage { get; }
	private protected virtual Frame? KeepAliveMessage => null;
	private protected virtual Frame? FinalizeMessage => null;
	private protected virtual bool WaitForConfiguration => false;
	private protected abstract Frame EncodeAudio(ReadOnlyMemory<byte> pcm);
	private protected abstract IEnumerable<StreamingSpeechEvent> ReadEvents(JsonElement message);
	private protected abstract StreamingSpeechEvent.Failed UpgradeError(int statusCode);

	private protected static Func<CancellationToken, Task<WebSocket>> Connector(Uri endpoint, string apiKey) =>
		async cancellationToken =>
		{
			if (string.IsNullOrWhiteSpace(apiKey))
				throw new ServiceFailure(new("no_api_key", "Chưa có API key. Nhập key trong Cài đặt."));
			var socket = new ClientWebSocket();
			try
			{
				socket.Options.CollectHttpResponseDetails = true;
				socket.Options.SetRequestHeader("Authorization", "Bearer " + apiKey.Trim());
				await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
				return socket;
			}
			catch (WebSocketException) when ((int)socket.HttpStatusCode >= 400)
			{
				int status = (int)socket.HttpStatusCode;
				socket.Dispose();
				throw new UpgradeFailure(status);
			}
			catch
			{
				socket.Dispose();
				throw;
			}
		};

	public async Task StartAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		Task worker;
		lock (gate)
		{
			ObjectDisposedException.ThrowIf(disposal != null, this);
			if (stopping) throw new InvalidOperationException("Kết nối giọng nói đã dừng.");
			worker = run ??= Task.Run(RunAsync);
		}
		try
		{
			await ready.Task.WaitAsync(StartupLimit, cancellationToken).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			Abort();
			await worker.ConfigureAwait(false);
			throw new InvalidOperationException("Dịch vụ giọng nói phản hồi quá chậm khi kết nối.");
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			Abort();
			await worker.ConfigureAwait(false);
			throw;
		}
	}

	public Task SendAsync(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		if (pcm.IsEmpty) return Task.CompletedTask;
		if (pcm.Length > MaxAudioBytes || pcm.Length % sizeof(short) != 0)
			throw new ArgumentException("Mỗi gói PCM16 phải chứa các mẫu đầy đủ và dài tối đa 1 giây.", nameof(pcm));
		Enqueue(EncodeAudio(pcm));
		return Task.CompletedTask;
	}

	public Task FinalizeAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		if (FinalizeMessage is Frame frame) Enqueue(frame);
		return Task.CompletedTask;
	}

	public async Task StopAsync(CancellationToken cancellationToken = default)
	{
		Task? worker;
		lock (gate)
		{
			stopping = true;
			worker = run;
			if (!cancellationToken.IsCancellationRequested) outgoing.Writer.TryComplete();
		}
		try
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (worker != null) await worker.WaitAsync(DrainLimit, cancellationToken).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			Abort();
			if (worker != null) await worker.ConfigureAwait(false);
			throw new InvalidOperationException("Dịch vụ giọng nói phản hồi quá chậm khi kết thúc.");
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			Abort();
			if (worker != null) await worker.ConfigureAwait(false);
			throw;
		}
	}

	public ValueTask DisposeAsync()
	{
		lock (gate)
		{
			if (disposal != null) return new ValueTask(disposal);
			Abort();
			disposal = CompleteDisposalAsync(run);
			return new ValueTask(disposal);
		}
	}

	private async Task CompleteDisposalAsync(Task? worker)
	{
		try
		{
			if (worker != null) await worker.ConfigureAwait(false);
		}
		finally
		{
			lock (gate) lifetime.Dispose();
		}
	}

	private void Abort()
	{
		lock (gate)
		{
			stopping = true;
			if (aborted) return;
			aborted = true;
			lifetime.Cancel();
			outgoing.Writer.TryComplete();
		}
	}

	private void Enqueue(Frame frame)
	{
		lock (gate)
		{
			if (run == null || stopping) throw new InvalidOperationException("Kết nối giọng nói chưa mở hoặc đã dừng.");
			if (!outgoing.Writer.TryWrite(frame))
				throw new InvalidOperationException("Đường truyền giọng nói quá chậm. Dừng và thử lại.");
		}
	}

	private async Task RunAsync()
	{
		using var io = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
		CancellationToken cancellationToken = io.Token;
		WebSocket? socket = null;
		Task? send = null;
		Task? receive = null;
		bool clean = false;
		StreamingSpeechEvent.Failed? failure = null;
		try
		{
			cancellationToken.ThrowIfCancellationRequested();
			socket = await connect(cancellationToken).ConfigureAwait(false);
			await WriteAsync(socket, Configuration, cancellationToken).ConfigureAwait(false);
			if (!WaitForConfiguration) MarkReady();
			receive = ReceiveAsync(socket, cancellationToken);
			send = SendLoopAsync(socket, cancellationToken);
			Task first = await Task.WhenAny(receive, send).ConfigureAwait(false);
			await first.ConfigureAwait(false);
			await receive.ConfigureAwait(false);
			clean = true;
		}
		catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
		catch (ServiceFailure e) { failure = e.Event; }
		catch (UpgradeFailure e) { failure = UpgradeError(e.StatusCode); }
		catch (Exception) when (lifetime.IsCancellationRequested) { }
		catch (Exception) { failure = new("network", "Mất kết nối với dịch vụ giọng nói. Kiểm tra mạng rồi thử lại."); }
		finally
		{
			lock (gate)
			{
				stopping = true;
				io.Cancel();
				outgoing.Writer.TryComplete();
			}
			await ObserveAsync(send).ConfigureAwait(false);
			await ObserveAsync(receive).ConfigureAwait(false);
			while (outgoing.Reader.TryRead(out _)) { }
			if (socket != null)
			{
				using (socket)
				{
					if (!lifetime.IsCancellationRequested &&
						(socket.State == WebSocketState.CloseReceived || clean && socket.State == WebSocketState.Open))
					{
						using var close = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
						close.CancelAfter(TimeSpan.FromSeconds(1));
						try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, close.Token).ConfigureAwait(false); }
						catch (WebSocketException) { }
						catch (OperationCanceledException) { }
					}
				}
			}
			if (failure != null && !lifetime.IsCancellationRequested) Publish(failure);
			Publish(new StreamingSpeechEvent.Closed());
			if (lifetime.IsCancellationRequested) ready.TrySetCanceled(lifetime.Token);
			else ready.TrySetException(new InvalidOperationException(failure?.Message ?? "Kết nối giọng nói đã dừng."));
		}
	}

	private async Task SendLoopAsync(WebSocket socket, CancellationToken cancellationToken)
	{
		await ready.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
		Frame? keepAlive = KeepAliveMessage;
		while (true)
		{
			while (outgoing.Reader.TryRead(out Frame frame))
				await WriteAsync(socket, frame, cancellationToken).ConfigureAwait(false);

			if (keepAlive == null)
			{
				if (!await outgoing.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) break;
				continue;
			}

			using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			idle.CancelAfter(KeepAliveInterval);
			try
			{
				if (!await outgoing.Reader.WaitToReadAsync(idle.Token).ConfigureAwait(false)) break;
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				await WriteAsync(socket, keepAlive.Value, cancellationToken).ConfigureAwait(false);
			}
		}
		await WriteAsync(socket, EndMessage, cancellationToken).ConfigureAwait(false);
	}

	private async Task ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
	{
		byte[] packet = new byte[8192];
		using var message = new MemoryStream();
		while (true)
		{
			var read = await socket.ReceiveAsync(packet.AsMemory(), cancellationToken).ConfigureAwait(false);
			if (read.MessageType == WebSocketMessageType.Close)
				throw new ServiceFailure(new("closed_early", "Dịch vụ giọng nói ngắt kết nối trước khi gửi hết kết quả."));
			if (read.Count > MaxMessageBytes - message.Length)
				throw new ServiceFailure(new("message_too_large", "Dữ liệu trả về từ dịch vụ giọng nói quá lớn."));

			message.Write(packet, 0, read.Count);
			if (!read.EndOfMessage) continue;
			using JsonDocument? document = Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
			message.SetLength(0);
			if (document == null || document.RootElement.ValueKind != JsonValueKind.Object) continue;
			foreach (StreamingSpeechEvent e in ReadEvents(document.RootElement))
			{
				cancellationToken.ThrowIfCancellationRequested();
				switch (e)
				{
					case StreamingSpeechEvent.Ready:
						MarkReady();
						break;
					case StreamingSpeechEvent.Failed failure:
						throw new ServiceFailure(failure);
					case StreamingSpeechEvent.Closed:
						return;
					case StreamingSpeechEvent.Finished:
						Publish(e);
						return;
					default:
						Publish(e);
						break;
				}
			}
		}
	}

	private void MarkReady()
	{
		if (ready.Task.IsCompleted || lifetime.IsCancellationRequested) return;
		Publish(new StreamingSpeechEvent.Ready());
		ready.TrySetResult();
	}

	private void Publish(StreamingSpeechEvent message)
	{
		if (EventReceived is not { } observers) return;
		foreach (Action<StreamingSpeechEvent> observer in observers.GetInvocationList())
		{
			try { observer(message); }
			catch (Exception) { /* An observer cannot strand the socket or other subscribers. */ }
		}
	}

	private static JsonDocument? Parse(ReadOnlyMemory<byte> message)
	{
		try { return JsonDocument.Parse(message); }
		catch (JsonException) { return null; }
	}

	private static ValueTask WriteAsync(WebSocket socket, Frame frame, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return socket.SendAsync(frame.Bytes.AsMemory(), frame.Type, endOfMessage: true, cancellationToken);
	}

	private static async Task ObserveAsync(Task? pending)
	{
		if (pending == null) return;
		try { await pending.ConfigureAwait(false); }
		catch (Exception) { /* The first failed loop has already reported the failure. */ }
	}

	private protected static JsonElement Field(JsonElement value, string name) =>
		value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement field) ? field : default;

	private protected static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

	private protected static int? Integer(JsonElement value) =>
		value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;
}
