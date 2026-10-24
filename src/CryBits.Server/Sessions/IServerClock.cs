namespace CryBits.Server.Sessions;

/// <summary>
/// A monotonic clock owned by the server.
/// </summary>
/// <remarks>
/// Session timeouts and deadlines read this seam, never the wall clock. A test supplies a fake clock and
/// advances it explicitly, so timeout behavior is deterministic.
/// </remarks>
public interface IServerClock
{
    /// <summary>The monotonic time in milliseconds since the clock started.</summary>
    long NowMilliseconds { get; }
}

/// <summary>
/// The production monotonic clock.
/// </summary>
/// <remarks>
/// The clock is process-local and monotonic. It is deliberately not <see cref="DateTimeOffset"/>: a
/// wall-clock adjustment must never resurrect an expired session or close a live one.
/// </remarks>
public sealed class MonotonicServerClock : IServerClock
{
    private readonly System.Diagnostics.Stopwatch _stopwatch = System.Diagnostics.Stopwatch.StartNew();

    /// <inheritdoc />
    public long NowMilliseconds => _stopwatch.ElapsedMilliseconds;
}
