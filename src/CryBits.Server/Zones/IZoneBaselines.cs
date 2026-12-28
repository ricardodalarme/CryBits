using CryBits.Core.Ids;

namespace CryBits.Server.Zones;

/// <summary>Which zones have something a new player can be shown.</summary>
public interface IZoneBaselines
{
    /// <summary>Returns whether a zone has a committed replication baseline.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <returns>
    /// <see langword="true"/> when the zone completed at least one authoritative tick and its journal holds
    /// a committed frame for it.
    /// </returns>
    /// <remarks>
    /// A baseline means "a tick committed a frame for this zone", not "a snapshot was built": the tick
    /// pipeline marks it after <c>ZoneState.EndTick</c>, on the success path only, so a faulted or aborted
    /// tick never marks one. The entry gate reads it to refuse a client no one could replicate from.
    /// </remarks>
    bool HasBaseline(ZoneId zone);
}
