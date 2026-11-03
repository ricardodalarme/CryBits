using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Domain.Party;

namespace CryBits.Server.Characters;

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

/// <summary>
/// Reports a released character to the world-scoped party registry.
/// </summary>
/// <remarks>
/// <para>
/// The party registry keeps an offline marker and a leader grace timer per member. Marking the member offline
/// on release is what lets <see cref="PartyRegistry.Advance"/> dissolve an abandoned party instead of keeping
/// it alive for the process lifetime.
/// </para>
/// <para>
/// The call is idempotent: a repeated release of the same key does not extend the grace period, because the
/// registry records the tick of the first disconnect only.
/// </para>
/// </remarks>
public sealed class PartySessionPresence : ISessionPresenceSink
{
    private readonly PartyRegistry _parties;

    /// <summary>Creates the seam over the world-scoped party registry.</summary>
    /// <param name="parties">The registry every zone's party system shares.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parties"/> is <see langword="null"/>.</exception>
    public PartySessionPresence(PartyRegistry parties) =>
        _parties = parties ?? throw new ArgumentNullException(nameof(parties));

    /// <summary>The registry this seam reports to.</summary>
    public PartyRegistry Parties => _parties;

    /// <inheritdoc />
    public bool SessionReleased(EntityKey characterKey, Tick tick) =>
        _parties.SetOffline(characterKey, tick);
}
