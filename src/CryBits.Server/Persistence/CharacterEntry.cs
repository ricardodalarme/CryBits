using CryBits.Content.Definitions;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Inventory;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Server.History;
using CryBits.Server.Ticking;
using CryBits.Simulation.GroundItems;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Trade;
using Microsoft.Extensions.Logging;
using System.Globalization;
using SimulationSnapshot = CryBits.Simulation.Snapshots.CharacterSnapshot;

namespace CryBits.Server.Persistence;

/// <summary>One character while bound, projected, owning custody, or having a pending pair.</summary>
internal sealed class CharacterEntry(Guid characterId, EntityKey key)
{
    /// <summary>The durable character identity.</summary>
    internal Guid CharacterId { get; } = characterId;

    /// <summary>The current entity key bound to this entry.</summary>
    internal EntityKey Key { get; set; } = key;

    /// <summary>The latest durable record; it holds exactly the simulated inventory.</summary>
    internal CharacterRecord Raw { get; set; } = null!;

    /// <summary>The authoritative tick the raw record was captured at.</summary>
    internal long RawTick { get; set; }

    /// <summary>Whether the character is currently in a world.</summary>
    internal bool Bound { get; set; }

    /// <summary>The running played-time total, or <see langword="null"/> when no longer accruing.</summary>
    internal PlayedClock? Played { get; set; }

    /// <summary>Whether a drain already consumed the retained projection.</summary>
    internal bool ProjectionConsumed { get; set; }

    /// <summary>Whether the character is in the world without a session.</summary>
    internal bool Lingering { get; set; }

    /// <summary>The record the last snapshot was projected into.</summary>
    internal CharacterRecord? Projected { get; set; }

    /// <summary>That snapshot. A field, so comparing with it copies nothing.</summary>
    internal SimulationSnapshot ProjectedFrom;
}

/// <summary>The authoritative played-time total of a character through one tick.</summary>
/// <param name="TotalTicks">The total played ticks already recorded for the character.</param>
/// <param name="SavedAtTick">The authoritative tick the total is current through.</param>
internal readonly record struct PlayedClock(long TotalTicks, long SavedAtTick);

/// <summary>Played-time changes to a durable record.</summary>
internal static class PlayedTime
{
    /// <summary>Updates the played-time total of a durable record.</summary>
    /// <param name="record">The record whose document is copied.</param>
    /// <param name="playedTicks">The new total; it must not be negative.</param>
    /// <returns>The same record when the total is unchanged, otherwise a record with the new total.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="playedTicks"/> is negative.</exception>
    internal static CharacterRecord WithPlayedTicks(CharacterRecord record, long playedTicks)
    {
        if (playedTicks == record.State.PlayedTicks)
        {
            return record;
        }

        return record.WithState(
            record.State with { PlayedTicks = playedTicks },
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
    }
}
