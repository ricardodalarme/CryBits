using CryBits.Client.Chat;
using CryBits.Client.Session;
using System.Collections.Concurrent;

namespace CryBits.Client.Screens.Shared;

/// <summary>
/// Keeps screen state on the game thread. A request completes on whatever thread the network used, so
/// everything after its <see langword="await"/> is queued here and applied by the next update.
/// </summary>
/// <remarks>
/// Start every async screen flow with <see cref="Run"/>, and never use <c>ConfigureAwait(false)</c>
/// inside one: that would move it off the game thread again.
/// </remarks>
public sealed class ScreenRequests(ChatLog log, Action changed)
{
    private readonly GameThreadQueue _queue = new();

    /// <summary>Starts a flow whose continuations come back to the game thread.</summary>
    /// <param name="work">The flow.</param>
    public Task Run(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_queue);
        try
        {
            return work();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Sends a request and shows its failure in the chat log.</summary>
    /// <param name="request">The request.</param>
    public void Send(Func<Task<ClientCommandResult>> request) => _ = Run(async () =>
    {
        ClientCommandResult result = await request();
        if (!result.Succeeded)
        {
            log.Add(result.Error!);
        }
    });

    // The queue is current while draining, so a flow with several awaits comes back here each time.
    internal void Apply()
    {
        if (_queue.IsEmpty)
        {
            return;
        }

        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_queue);
        try
        {
            if (_queue.Drain())
            {
                changed();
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
