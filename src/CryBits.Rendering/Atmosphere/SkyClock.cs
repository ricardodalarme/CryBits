namespace CryBits.Rendering.Atmosphere;

/// <summary>
/// The time of the sky, in seconds of the world. It follows the server's tick, keeps running between
/// snapshots and never goes backwards, so weather and daylight do not stall or repeat.
/// </summary>
public sealed class SkyClock
{
    // Further behind than this, the clock jumps instead of hurrying.
    private const double JumpSeconds = 2;

    // Further ahead than this, the server restarted its count.
    private const double RestartSeconds = 60;

    private ulong _tick;
    private double _sinceTick;
    private bool _started;

    /// <summary>Seconds of the world.</summary>
    public double Seconds { get; private set; }

    /// <summary>Moves the clock on by one frame.</summary>
    /// <param name="frameSeconds">Real seconds since the last frame.</param>
    /// <param name="worldTick">The newest world tick heard from the server.</param>
    /// <param name="hertz">Server ticks per second.</param>
    public void Advance(double frameSeconds, ulong worldTick, int hertz)
    {
        if (worldTick != _tick)
        {
            _tick = worldTick;
            _sinceTick = 0;
        }
        else
        {
            _sinceTick += frameSeconds;
        }

        var server = (_tick / (double)hertz) + _sinceTick;
        var next = Seconds + frameSeconds;
        if (!_started || server - next > JumpSeconds || next - server > RestartSeconds)
        {
            Seconds = server;
            _started = true;
            return;
        }

        // A little faster or slower until it agrees with the server; never back.
        var most = frameSeconds / 2;
        Seconds = next + Math.Clamp(server - next, -most, most);
    }
}
