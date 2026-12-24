namespace CryBits.Simulation.Systems.Quests;

/// <summary>
/// Says which day it is, so that daily quests can come back. The host answers it; the simulation never reads a
/// clock itself. A host without one never brings a daily quest back.
/// </summary>
public interface IGameDay
{
    /// <summary>A number above zero that goes up by one at each daily reset.</summary>
    int Today { get; }
}
