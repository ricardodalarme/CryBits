using CryBits.Simulation.Systems.Quests;

namespace CryBits.Server.Composition;

/// <summary>Days counted from the Unix epoch: daily quests come back at midnight UTC.</summary>
/// <param name="time">The server's clock.</param>
public sealed class UtcGameDay(TimeProvider time) : IGameDay
{
    /// <inheritdoc />
    public int Today => (int)(time.GetUtcNow().ToUnixTimeSeconds() / 86_400);
}
