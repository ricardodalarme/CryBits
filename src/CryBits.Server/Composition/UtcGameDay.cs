using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Quests;

namespace CryBits.Server.Composition;

/// <summary>
/// Days counted from the Unix epoch: daily quests come back at midnight UTC. The day is read once between
/// ticks and held, so the simulation never reads a clock and a recording can say which day each tick saw.
/// </summary>
/// <param name="time">The server's clock.</param>
public sealed class UtcGameDay(TimeProvider time) : IGameDay
{
    private volatile int _today;
    private bool _held;

    /// <inheritdoc />
    public int Today => _today;

    /// <summary>Reads the clock. The tick host calls this before each tick.</summary>
    /// <returns><see langword="true"/> when the day changed, which a recording must note.</returns>
    public bool Sample()
    {
        var today = (int)(time.GetUtcNow().ToUnixTimeSeconds() / 86_400);
        if (_held || today == _today)
        {
            return false;
        }

        _today = today;
        return true;
    }

    /// <summary>Stops following the clock and says which day it is, as a replay does.</summary>
    /// <param name="day">The recorded day.</param>
    public void Hold(int day)
    {
        _held = true;
        _today = day;
    }
}
