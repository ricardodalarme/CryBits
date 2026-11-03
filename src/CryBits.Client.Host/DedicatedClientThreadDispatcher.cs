using System.Collections.Concurrent;
using CryBits.Client.Composition.Audio;

namespace CryBits.Client.Host;

/// <summary>
/// A dedicated thread for device-bound client work.
/// </summary>
/// <remarks>
/// <para>
/// A MonoGame/OpenAL context is bound to the thread that created it. The host creates one thread for the
/// client loop and creates, updates, and disposes the audio engine there. A Generic Host stop continuation
/// runs on a pool thread, so <see cref="AudioHost"/> marshals its dispose back through this dispatcher.
/// </para>
/// <para>
/// Work is a bounded queue drained in order. <see cref="InvokeAsync"/> waits for the action, which is what
/// the loop and the disposal path need; the queue is generous because the loop only posts one action per
/// frame.
/// </para>
/// </remarks>
public sealed class DedicatedClientThreadDispatcher : IClientThreadDispatcher, IAsyncDisposable
{
    private readonly BlockingCollection<Action> _queue = new(new ConcurrentQueue<Action>(), boundedCapacity: 1024);
    private readonly Thread _thread;
    private int _ownerThreadId;
    private int _disposed;

    /// <summary>Starts the loop thread.</summary>
    public DedicatedClientThreadDispatcher()
    {
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "crybits-client",
        };

        _thread.Start();
    }

    /// <inheritdoc />
    public bool IsOwnerThread => Environment.CurrentManagedThreadId == Volatile.Read(ref _ownerThreadId);

    /// <inheritdoc />
    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (IsOwnerThread)
        {
            action();
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            _queue.Add(() =>
            {
                try
                {
                    action();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
            });
        }
        catch (InvalidOperationException)
        {
            completion.SetException(new ObjectDisposedException(nameof(DedicatedClientThreadDispatcher)));
        }

        return completion.Task;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _queue.CompleteAdding();

        // The thread is a background thread; joining it keeps a test from observing a half-disposed device.
        await Task.Run(() => _thread.Join(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
        _queue.Dispose();
    }

    private void Run()
    {
        Volatile.Write(ref _ownerThreadId, Environment.CurrentManagedThreadId);

        foreach (Action action in _queue.GetConsumingEnumerable())
        {
            action();
        }
    }
}
