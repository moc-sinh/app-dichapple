using System;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// A key tried before a meeting depends on it. The answer is the service's own, over the connection Hội
/// thoại itself uses: Soniox is sent half a second of silence (next to nothing on the bill), Google is
/// asked for its list of voices (free). Nothing is kept, and the key is never written into a message.
/// </summary>
public static class KeyCheck
{
	public enum Outcomes
	{
		Works,
		BadKey,
		NoCredit,
		Network,
		Refused,
	}

	/// <summary>`Message` is what the person reads; `Detail` is for the log (a model, a code), never the key.</summary>
	public sealed record Result(Outcomes Outcome, string Message, string Detail = "")
	{
		public bool Works => Outcome == Outcomes.Works;
	}

	/// <summary>How long a service is waited for before the check gives up.</summary>
	public static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);

	/// <summary>
	/// Opens a Soniox session with `apiKey` as a meeting would (the newest model first, the one before when
	/// Soniox refuses it), sends half a second of silence and asks for it to be settled. Any answer that is
	/// not a refusal means the key and the model are taken.
	/// </summary>
	public static async Task<Result> SonioxAsync(string apiKey, CancellationToken cancel = default, string url = SonioxSession.Url,
		SocketLink.Connector? connect = null, TimeSpan? patience = null)
	{
		string key = apiKey.Trim();
		if (key.Length == 0) return new Result(Outcomes.BadKey, "Chưa có key Soniox để kiểm tra.");
		// The session is used on one thread at a time, as a meeting uses it: here, whoever holds the gate.
		var gate = new object();
		var answer = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
		var session = new SonioxSession(key, ConversationLanguage.Vietnamese.Code, new[] { "en", "vi" }, "",
			action => { lock (gate) action(); }, url: url, connect: connect);
		session.OnEvent = e =>
		{
			switch (e)
			{
				case SonioxEvent.Tokens:
				case SonioxEvent.Processed:
				case SonioxEvent.Finished:
					answer.TrySetResult(new Result(Outcomes.Works, "Key Soniox dùng được.", session.Model));
					break;
				case SonioxEvent.Failed failed:
					answer.TrySetResult(SonioxFailure(failed, key));
					break;
				case SonioxEvent.Closed:
					answer.TrySetResult(new Result(Outcomes.Network, "Soniox đóng kết nối mà không trả lời. Thử lại sau ít phút.", "closed"));
					break;
			}
		};
		using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
		limit.CancelAfter(patience ?? Patience);
		using CancellationTokenRegistration stop = limit.Token.Register(() =>
		{
			if (cancel.IsCancellationRequested) answer.TrySetCanceled(cancel);
			else answer.TrySetResult(new Result(Outcomes.Network, "Soniox không trả lời. Kiểm tra mạng rồi thử lại.", "timeout"));
		});
		lock (gate)
		{
			session.Open();
			byte[] silence = new byte[Pcm.Rate / 10 * 2];
			for (int i = 0; i < 5; i++) session.Send(silence);
			session.Settle();
		}
		try
		{
			return await answer.Task.ConfigureAwait(false);
		}
		finally
		{
			lock (gate) session.Close();
		}
	}

	private static Result SonioxFailure(SonioxEvent.Failed failed, string key)
	{
		string said = failed.Message.Replace(key, "…", StringComparison.Ordinal);
		string detail = failed.Code.ToString(System.Globalization.CultureInfo.InvariantCulture);
		return failed.Code switch
		{
			401 => new Result(Outcomes.BadKey, "Key Soniox không đúng. Chép lại key ở console.soniox.com rồi dán vào đây.", detail),
			402 or 429 => new Result(Outcomes.NoCredit,
				"Key đúng, nhưng tài khoản Soniox hết tiền hoặc đang bị giới hạn. Nạp thêm ở console.soniox.com.", detail),
			-1 => new Result(Outcomes.Network, "Không kết nối được Soniox. Kiểm tra mạng rồi thử lại.", detail),
			_ => new Result(Outcomes.Refused, said.Length == 0 ? $"Soniox gặp lỗi ({failed.Code})." : "Soniox từ chối: " + said, detail),
		};
	}

	/// <summary>Asks Google for its Vietnamese voices with `apiKey`: the key, the API switched on, the quota.</summary>
	public static async Task<Result> GoogleAsync(string apiKey, CancellationToken cancel = default, GoogleVoice? voice = null,
		TimeSpan? patience = null)
	{
		string key = apiKey.Trim();
		if (key.Length == 0) return new Result(Outcomes.BadKey, "Chưa có key Google để kiểm tra.");
		using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
		limit.CancelAfter(patience ?? Patience);
		GoogleVoice.Failure? failure;
		try
		{
			failure = await (voice ?? new GoogleVoice(key)).CheckAsync(limit.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
		{
			return new Result(Outcomes.Network, "Google không trả lời. Kiểm tra mạng rồi thử lại.", "timeout");
		}
		if (failure == null) return new Result(Outcomes.Works, "Key Google dùng được.");
		Outcomes outcome = failure.Kind switch
		{
			GoogleVoice.Failure.Kinds.BadKey => Outcomes.BadKey,
			GoogleVoice.Failure.Kinds.Billing or GoogleVoice.Failure.Kinds.Quota => Outcomes.NoCredit,
			GoogleVoice.Failure.Kinds.Network or GoogleVoice.Failure.Kinds.Busy => Outcomes.Network,
			_ => Outcomes.Refused,
		};
		string message = failure.Kind == GoogleVoice.Failure.Kinds.BadKey
			? "Key Google không đúng. Chép lại key ở console.cloud.google.com rồi dán vào đây."
			: failure.Message.Replace(key, "…", StringComparison.Ordinal);
		return new Result(outcome, message, failure.Kind.ToString());
	}
}
