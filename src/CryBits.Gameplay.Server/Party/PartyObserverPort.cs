using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Server.Party;

/// <summary>One live observer of the world as party notices see it.</summary>
/// <param name="Session">The observer's session identity value.</param>
/// <param name="Zone">The zone the observer follows.</param>
/// <param name="Character">The durable character identity.</param>
/// <param name="LocalPlayer">The zone-local entity handle of the character.</param>
public readonly record struct PartyObserver(Guid Session, ZoneId Zone, EntityKey Character, EntityHandle LocalPlayer);

/// <summary>What the party feature asks of the server that owns the observers.</summary>
public interface IPartyObservers
{
    /// <summary>Copies the live observers into <paramref name="observers"/>.</summary>
    /// <param name="observers">The caller's scratch list.</param>
    void Collect(ICollection<PartyObserver> observers);

    /// <summary>Reads a live party member's name and health.</summary>
    /// <param name="member">The durable character identity.</param>
    /// <param name="name">The member's name.</param>
    /// <param name="hp">The member's current health.</param>
    /// <param name="maxHp">The member's maximum health.</param>
    /// <returns><see langword="true"/> when the member has a live player entity.</returns>
    bool TryReadMember(EntityKey member, out FixedString64 name, out int hp, out int maxHp);

    /// <summary>Offers one fact to a character's live observer through the game's event route.</summary>
    /// <typeparam name="TFact">The registered event type.</typeparam>
    /// <param name="character">The durable character identity.</param>
    /// <param name="fact">The fact.</param>
    /// <param name="tick">The authoritative tick.</param>
    void Send<TFact>(EntityKey character, in TFact fact, Tick tick)
        where TFact : struct;

    /// <summary>Reports a lost party-change notification.</summary>
    /// <param name="dropped">The number of newly dropped facts.</param>
    /// <param name="total">The total number of dropped facts.</param>
    void WarnDroppedChanges(int dropped, int total);
}
