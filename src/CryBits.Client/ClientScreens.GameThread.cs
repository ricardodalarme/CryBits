using System.Collections.Concurrent;

namespace CryBits.Client;

/// <summary>
/// Keeps screen state on the game thread. A request completes on whatever thread the network used, so
/// everything after its <see langword="await"/> is queued here and applied by <see cref="Update"/>.
/// </summary>
/// <remarks>
/// Start every async screen flow with <see cref="OnGameThread"/>, and never use
/// <c>ConfigureAwait(false)</c> inside one: that would move it off the game thread again.
/// </remarks>
public sealed partial class ClientScreens
{
    private readonly GameThreadQueue _gameThread = new();

    private Task OnGameThread(Func<Task> work)
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_gameThread);
        try
        {
            return work();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    // The context is current while draining, so a flow with several awaits comes back here each time.
    private void ApplyCompletions()
    {
        if (_gameThread.IsEmpty)
        {
            return;
        }

        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_gameThread);
        try
        {
            if (_gameThread.Drain())
            {
                Bindings.Changed();
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class GameThreadQueue : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _posted = new();

        public bool IsEmpty => _posted.IsEmpty;

        public override void Post(SendOrPostCallback d, object? state) => _posted.Enqueue((d, state));

        public override SynchronizationContext CreateCopy() => this;

        public bool Drain()
        {
            // Only what was waiting: work posted while draining is applied on the next frame.
            var drained = 0;
            for (var count = _posted.Count; count > 0 && _posted.TryDequeue(out var next); count--)
            {
                drained++;
                next.Callback(next.State);
            }

            return drained > 0;
        }
    }
}
