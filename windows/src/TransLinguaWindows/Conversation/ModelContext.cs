using System;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// A thread of its own that runs what is posted to it, one thing at a time, in order: Hội thoại's
/// model where there is no window's thread to run it on (the checks, the tools). As the phones' main
/// thread, everything the model does happens there.
/// </summary>
public sealed class ModelContext : SynchronizationContext, IDisposable
{
	private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
	private readonly Thread _thread;

	public ModelContext(string name = "MSTrans Hội thoại")
	{
		_thread = new Thread(Run) { IsBackground = true, Name = name };
		_thread.Start();
	}

	/// <summary>Something posted threw: it is reported here (the thread goes on).</summary>
	public event Action<Exception>? Unhandled;

	public bool IsCurrent => Thread.CurrentThread == _thread;

	public override void Post(SendOrPostCallback callback, object? state)
	{
		try
		{
			_queue.Add((callback, state));
		}
		catch (InvalidOperationException)
		{
			// Disposed: nothing more runs.
		}
	}

	/// <summary>Runs `callback` on the thread and waits for it.</summary>
	public override void Send(SendOrPostCallback callback, object? state)
	{
		if (IsCurrent)
		{
			callback(state);
			return;
		}
		using var done = new ManualResetEventSlim();
		Exception? error = null;
		Post(_ =>
		{
			try { callback(state); }
			catch (Exception e) { error = e; }
			finally { done.Set(); }
		}, null);
		done.Wait();
		if (error != null) ExceptionDispatchInfo.Throw(error);
	}

	/// <summary>Runs `work` on the thread and returns what it gives.</summary>
	public T Run<T>(Func<T> work)
	{
		T result = default!;
		Send(_ => result = work(), null);
		return result;
	}

	public void Run(Action work) => Send(_ => work(), null);

	public override SynchronizationContext CreateCopy() => this;

	public void Dispose() => _queue.CompleteAdding();

	private void Run()
	{
		SetSynchronizationContext(this);
		foreach (var (callback, state) in _queue.GetConsumingEnumerable())
		{
			try
			{
				callback(state);
			}
			catch (Exception error)
			{
				Unhandled?.Invoke(error);
			}
		}
	}
}
