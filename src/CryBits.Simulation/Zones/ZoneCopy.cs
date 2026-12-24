using CryBits.Core.Ids;

namespace CryBits.Simulation.Zones;

/// <summary>Says that a zone is one party's or player's copy of a map and runs only that map.</summary>
/// <param name="Map">The copied map.</param>
public sealed record ZoneCopy(MapId Map);
