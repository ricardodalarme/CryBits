using CryBits.Persistence.Models;

namespace CryBits.Server.Persistence;

/// <summary>
/// Adjusts a loaded character record for ground stacks that are still held by live custody.
/// </summary>
/// <remarks>
/// While a dropped stack is held as custody of its owner, a durable save writes the stack back into the
/// owner's record so a stop before pickup conserves it. Loading that same record while the ground stack is
/// still live would therefore show the stack twice: once in the inventory and once on the ground, while a
/// released stack that is no longer anywhere in the world belongs back in the loaded inventory. The load
/// path captures a ticket before it reads the row and completes it once the row is available, so a pickup,
/// drop, or zone release that lands while the read is in flight is not lost or duplicated.
/// </remarks>
public interface ILiveItemCustodyLoad
{
    /// <summary>Captures the live custody state of a character before its durable row is loaded.</summary>
    /// <param name="characterId">The durable character identity that is about to be loaded.</param>
    /// <returns>The ticket to pass to <see cref="CompleteLoad"/> once the row is available.</returns>
    ItemCustodyLoadTicket BeginLoad(Guid characterId);

    /// <summary>Reconciles a loaded record with the custody state captured by the ticket.</summary>
    /// <param name="ticket">The ticket captured by <see cref="BeginLoad"/>.</param>
    /// <param name="loaded">The record read from storage.</param>
    /// <returns>The record the session should simulate, without live ground stacks it would duplicate.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="loaded"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The adjustment is applied once per load and consumes any released stacks that are now part of the
    /// returned record. Callers must use the returned record for both the spawn components and the session
    /// snapshot; binding it again must not subtract the same live escrow a second time.
    /// </remarks>
    CharacterRecord CompleteLoad(in ItemCustodyLoadTicket ticket, CharacterRecord loaded);
}

/// <summary>
/// The live custody snapshot captured before a character row is read.
/// </summary>
/// <remarks>
/// The ticket carries the entry reference and revision observed at <see cref="ILiveItemCustodyLoad.BeginLoad"/>
/// so <see cref="ILiveItemCustodyLoad.CompleteLoad"/> can tell whether custody changed while the read was
/// in flight. A default ticket represents a load with no captured entry.
/// </remarks>
public readonly struct ItemCustodyLoadTicket
{
    internal ItemCustodyLoadTicket(
        Guid characterId,
        TickCharacterPersistence.CharacterEntry? entry,
        long revision)
    {
        CharacterId = characterId;
        Entry = entry;
        Revision = revision;
    }

    /// <summary>The durable character identity the ticket was captured for.</summary>
    internal Guid CharacterId { get; }

    /// <summary>The custody entry observed at capture time, or <see langword="null"/> when none existed.</summary>
    internal TickCharacterPersistence.CharacterEntry? Entry { get; }

    /// <summary>The custody revision observed at capture time.</summary>
    internal long Revision { get; }
}
