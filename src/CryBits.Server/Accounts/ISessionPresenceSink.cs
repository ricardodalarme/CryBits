using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Server.Accounts;

/// <summary>
/// The seam a released character is reported to.
/// </summary>
/// <remarks>
/// <para>
/// A session owns the character's presence. Releasing the tick-side observer is the moment the server knows
/// the character left the world, so that is where the world-scoped aggregates have to learn about it: the
/// party registry would otherwise keep the member online forever, because nothing else in the tick revisits
/// it.
/// </para>
/// <para>
/// The seam is deliberately narrow. It carries the durable key and the authoritative tick only, so the host
/// does not depend on the party domain and a host without a party aggregate binds nothing. An implementation
/// runs on the tick thread, must not perform I/O, and must not mutate the zone world.
/// </para>
/// </remarks>
public interface ISessionPresenceSink
{
    /// <summary>Reports that a character is no longer present in the world.</summary>
    /// <param name="characterKey">The durable identity of the character that left.</param>
    /// <param name="tick">The authoritative tick of the release.</param>
    /// <returns><see langword="true"/> when the aggregate knew the character.</returns>
    bool SessionReleased(EntityKey characterKey, Tick tick);
}
