namespace CryBits.Networking.Channels;

/// <summary>
/// A one-shot awaitable signal used to wake a waiting receive, accept, or send.
/// </summary>
/// <remarks>
/// A signal carries no state: <see cref="Set"/> completes whoever is waiting at that moment, and a
/// waiter that arrives later waits for the next <see cref="Set"/>. Callers therefore re-check their
/// queue in a loop instead of treating a wake-up as data.
/// </remarks>
internal sealed class AsyncSignal
{
    private readonly Lock _gate = new();
    private TaskCompletionSource<bool>? _pending;

    /// <summary>Returns a task that completes on the next <see cref="Set"/> or when <paramref name="ct"/> fires.</summary>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The wait task.</returns>
    public Task WaitAsync(CancellationToken ct)
    {
        TaskCompletionSource<bool> pending;
        lock (_gate)
        {
            pending = _pending ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        return pending.Task.WaitAsync(ct);
    }

    /// <summary>Completes the current waiter, if any.</summary>
    public void Set()
    {
        TaskCompletionSource<bool>? pending;
        lock (_gate)
        {
            pending = _pending;
            _pending = null;
        }

        pending?.TrySetResult(true);
    }
}
