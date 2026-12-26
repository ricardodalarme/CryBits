using CryBits.Contracts.Characters;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Models;
using InventoryState = CryBits.Contracts.Inventory.InventoryState;
using VitalPools = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Server.Characters;

/// <summary>
/// The single mapper between a durable character document, a simulation spawn request, and the runtime
/// snapshot.
/// </summary>
/// <remarks>
/// <para>
/// Every character read and write crosses this type. No other component field-by-field mapper is allowed:
/// a duplicate mapper is how a durable field silently stops reaching the simulation.
/// </para>
/// <para>
/// The mapper validates the required state before it produces components. A missing class, name,
/// placement, vitals, or slot entry is an explicit <see cref="CharacterErrors.MissingState"/> failure,
/// never a default value or a skipped component.
/// </para>
/// </remarks>
public static class CharacterStateMapper
{
    /// <summary>Builds a validated spawn request from a durable record.</summary>
    /// <param name="record">The record loaded for the session.</param>
    /// <param name="key">The stable entity key assigned to the spawn.</param>
    /// <param name="accessLevel">The account access level.</param>
    /// <param name="party">The authoritative durable party, or <see langword="null"/> when the character has none.</param>
    /// <returns>The spawn request, or a stable failure when required state is missing.</returns>
    public static Result<CharacterSpawnRequest> ToSpawn(
        CharacterRecord? record,
        EntityKey key,
        byte accessLevel,
        PartyRecord? party = null)
    {
        if (record is null)
        {
            return Result<CharacterSpawnRequest>.Fail(
                CharacterErrors.MissingStateError(nameof(CharacterRecord)));
        }

        if (key.IsEmpty)
        {
            return Result<CharacterSpawnRequest>.Fail(
                CharacterErrors.MissingStateError(nameof(EntityKey)));
        }

        var validation = Validate(record);
        if (validation.IsFailure)
        {
            return Result<CharacterSpawnRequest>.Fail(validation.Error);
        }

        var state = record.State;
        if (!TryBuildComponents(state, accessLevel, out var components, out var error))
        {
            return Result<CharacterSpawnRequest>.Fail(error);
        }

        return Result<CharacterSpawnRequest>.Ok(
            new CharacterSpawnRequest(record, key, accessLevel, components, party));
    }

    /// <summary>Projects a spawn request onto its runtime snapshot.</summary>
    /// <param name="spawn">The spawn request.</param>
    /// <returns>The runtime snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    public static CharacterSnapshot ToSnapshot(CharacterSpawnRequest spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);
        return new CharacterSnapshot(spawn);
    }

    /// <summary>
    /// Projects a simulated state document onto an existing runtime snapshot.
    /// </summary>
    /// <param name="snapshot">The snapshot the session loaded.</param>
    /// <param name="state">The latest simulated state.</param>
    /// <returns>A snapshot whose durable record carries <paramref name="state"/>.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="state"/> fails validation.</exception>
    /// <remarks>
    /// This is the only projection path from simulation state to the drain snapshot. The record identity,
    /// optimistic version, and content revision are preserved; only the mutable document changes.
    /// </remarks>
    public static CharacterSnapshot ToSnapshot(CharacterSnapshot snapshot, CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(state);

        var validation = Validate(state);
        if (validation.IsFailure)
        {
            throw new ArgumentException(
                "The projected character state is invalid: " + validation.Error.Code,
                nameof(state));
        }

        return snapshot with
        {
            Spawn = snapshot.Spawn with
            {
                Record = snapshot.Record.WithState(
                    state,
                    snapshot.Record.ContentRevision,
                    snapshot.Record.UpdatedAt,
                    state.LastSeenAt),
            },
        };
    }

    /// <summary>Returns the durable state behind a spawn request.</summary>
    /// <param name="spawn">The spawn request.</param>
    /// <returns>The durable state document.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    public static CharacterState ToState(CharacterSpawnRequest spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);
        return spawn.State;
    }

    /// <summary>Returns the durable record behind a runtime snapshot.</summary>
    /// <param name="snapshot">The runtime snapshot.</param>
    /// <returns>The durable record.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public static CharacterRecord ToRecord(CharacterSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.Record;
    }

    /// <summary>Validates the required state of a durable record.</summary>
    /// <param name="record">The record to validate.</param>
    /// <returns>Success, or a missing-state failure naming the first missing field.</returns>
    public static Result Validate(CharacterRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.Id == Guid.Empty)
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterRecord.Id)));
        }

        if (record.AccountId == Guid.Empty)
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterRecord.AccountId)));
        }

        if (record.ContentRevision.IsEmpty)
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterRecord.ContentRevision)));
        }

        if (string.IsNullOrWhiteSpace(record.NameDisplay))
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterRecord.NameDisplay)));
        }

        if (record.StateSchemaVersion != CharacterState.CurrentSchemaVersion)
        {
            // Deliberate policy: an older or newer document schema is rejected, never migrated on read.
            // Silent migration hides a lost field; the persistence layer owns schema upgrades.
            return Result.Fail(
                CharacterErrors.MissingStateError(nameof(CharacterRecord.StateSchemaVersion)));
        }

        return Validate(record.State);
    }

    /// <summary>Validates the required state of a durable document.</summary>
    /// <param name="state">The document to validate.</param>
    /// <returns>Success, or a missing-state failure naming the first missing field.</returns>
    public static Result Validate(CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.ClassId.IsEmpty)
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.ClassId)));
        }

        if (state.Zone.IsEmpty)
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.Zone)));
        }

        if (state.Map.IsEmpty)
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.Map)));
        }

        if (string.IsNullOrWhiteSpace(state.DisplayName))
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.DisplayName)));
        }

        if (state.Level < 1)
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.Level)));
        }

        if (state.Vitals.MaxHp <= 0 || state.Vitals.MaxMp < 0)
        {
            return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.Vitals)));
        }

        foreach (var slot in state.Inventory)
        {
            if (!slot.IsValid)
            {
                return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.Inventory)));
            }
        }

        foreach (var slot in state.Equipment)
        {
            if (!slot.IsValid)
            {
                return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.Equipment)));
            }
        }

        foreach (var slot in state.Hotbar)
        {
            if (!slot.IsValid)
            {
                return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.Hotbar)));
            }
        }

        foreach (var slot in state.Quests)
        {
            if (!slot.IsValid || slot.Quest.IsEmpty)
            {
                return Result.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.Quests)));
            }
        }

        return Result.Ok();
    }

    private static bool TryBuildComponents(
        CharacterState state,
        byte accessLevel,
        out PlayerSpawnComponents components,
        out Error error)
    {
        components = null!;
        error = default;

        FixedString64 name;
        try
        {
            name = FixedString64.From(state.DisplayName);
        }
        catch (ArgumentException)
        {
            error = CharacterErrors.MissingStateError(nameof(CharacterState.DisplayName));
            return false;
        }

        var inventory = InventoryState.Empty;
        foreach (var slot in state.Inventory)
        {
            inventory = inventory.WithSlot(slot.Slot, new ItemStack(slot.Item, slot.Amount));
        }

        var equipment = EquipmentState.Empty;
        foreach (var slot in state.Equipment)
        {
            if (!slot.IsEmpty)
            {
                equipment = equipment.With(slot.Slot, new ItemStack(slot.Item, 1));
            }
        }

        var hotbar = HotbarState.Empty;
        foreach (var slot in state.Hotbar)
        {
            if (!slot.IsEmpty)
            {
                hotbar = hotbar.With(slot.Slot, new HotbarSlot(slot.Item, slot.IsSpell ? SlotType.Spell : SlotType.Inventory));
            }
        }

        var quests = default(QuestLog);
        foreach (var slot in state.Quests)
        {
            quests = quests.With(
                slot.Slot,
                new QuestEntry(
                    slot.Quest,
                    slot.Kills0,
                    slot.Kills1,
                    slot.Kills2,
                    slot.Kills3,
                    slot.Done));
        }

        components = new PlayerSpawnComponents(
            new Position(state.Map, state.World, state.Facing),
            new PlayerProfile(name, state.ClassId, accessLevel),
            new MovementState(0, MovementMode.Walk, 0, false),
            new ProgressionState(
                state.Experience,
                state.Level,
                state.StatPoints,
                state.AllocatedStats.Strength,
                state.AllocatedStats.Endurance,
                state.AllocatedStats.Intelligence,
                state.AllocatedStats.Agility,
                state.AllocatedStats.Will),
            new VitalPools(state.Vitals.Hp, state.Vitals.Mp, state.Vitals.MaxHp, state.Vitals.MaxMp),
            inventory,
            equipment,
            hotbar,
            quests);
        return true;
    }
}
