using CryBits.Core.Ids;

namespace CryBits.Server.Saving.Ledgers;

/// <summary>
/// Zone-scoped staging protocol implemented by durable ledgers so <see cref="TickCharacterPersistence"/>
/// drives them uniformly across a zone tick's begin, prepare, commit and discard lifecycle.
/// </summary>
/// <remarks>
/// Lock order is strictly <c>SaveScheduler.HandoverGate -&gt; CharacterRoster.Gate -&gt; queue/worker</c>.
/// Implementations never acquire locks in reverse order and never block on I/O.
/// </remarks>
internal interface IZoneStagedLedger
{
    /// <summary>Whether any effect has been staged for the active zone scope.</summary>
    bool HasStaged { get; }

    /// <summary>Opens a new staging scope for <paramref name="zone"/>, clearing any leftover staged items.</summary>
    void BeginZone(ZoneId zone);

    /// <summary>Closes the staging scope so later calls apply immediately rather than staging.</summary>
    void CloseZone();

    /// <summary>Clears staged items and closes any open staging scope.</summary>
    void DiscardStaged();

    /// <summary>Adds every entity key touched by a staged effect so custom equipment can be adopted before commit.</summary>
    void AddStagedKeys(HashSet<EntityKey> saved);

    /// <summary>
    /// Validates staged effects for <paramref name="zone"/> before the zone tick commits, throwing a commit refusal
    /// on violation.
    /// </summary>
    /// <returns>How many atomic worker group saves the staged effects require.</returns>
    int PrepareStaged(ZoneId zone);

    /// <summary>Commits all staged effects for <paramref name="zone"/> to the persistence worker.</summary>
    void CommitStaged(ZoneId zone);
}
