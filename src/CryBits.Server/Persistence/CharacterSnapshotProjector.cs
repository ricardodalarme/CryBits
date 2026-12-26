using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Persistence.Models;
using System.Linq;
using EquipmentState = CryBits.Contracts.Components.EquipmentState;
using InventoryState = CryBits.Contracts.Components.InventoryState;
using QuestLog = CryBits.Contracts.Components.QuestLog;
using SimulationSnapshot = CryBits.Simulation.Snapshots.CharacterSnapshot;

namespace CryBits.Server.Persistence;

/// <summary>
/// Projects one immutable simulation snapshot onto the durable character document.
/// </summary>
/// <remarks>
/// <para>
/// This is the tick-side persistence boundary. The simulation snapshot carries only simulated state; the
/// durable identity, account, optimistic version, and creation timestamps come from the record the session
/// loaded, which is bound to the character's entity key before the tick can extract a snapshot. A
/// projection therefore never invents an identity or a version, and it never writes a record the loader did
/// not supply.
/// </para>
/// <para>
/// A projection that cannot preserve the durable invariants fails instead of writing a partial document: a
/// changed class, an empty placement, an out-of-range vital pool, or a slot shape the durable model rejects
/// is refused and reported, so the last known good row survives and the failure is visible.
/// </para>
/// <para>
/// Party identity is deliberately preserved from the loaded record. The simulation party identity is a
/// deterministic <c>ulong</c>, the durable party is a <see cref="Guid"/>, and mapping between them is an
/// explicit W7-H decision; until it lands, a save must not overwrite a membership it cannot express.
/// </para>
/// <para>
/// <c>PlayedTicks</c> is supplied by the caller, which owns the authoritative-tick accumulator while the
/// character is bound to the world. The simulation snapshot carries no playtime, and guessing one from the
/// tick number would count downtime, reloads, and every character on the server as playtime.
/// </para>
/// <para>
/// The projector runs on the tick thread and allocates only the immutable document arrays. It performs no
/// I/O and consults no clock; the caller supplies the write timestamp.
/// </para>
/// </remarks>
public static class CharacterSnapshotProjector
{
    /// <summary>Projects a simulation snapshot onto the loaded record.</summary>
    /// <param name="baseline">The record the session loaded, carrying identity and version.</param>
    /// <param name="snapshot">The snapshot the persistence phase extracted.</param>
    /// <param name="updatedAt">The wall-clock timestamp of the write.</param>
    /// <param name="record">The projected record when the projection succeeded.</param>
    /// <param name="errorCode">A stable failure code when the projection was refused.</param>
    /// <param name="playedTicks">
    /// The total played time to write, or <see langword="null"/> to keep the loaded value. The caller owns
    /// the accumulator: the simulation snapshot carries no playtime, and deriving one from the tick number
    /// would count downtime, reloads, and every other character as playtime.
    /// </param>
    /// <returns><see langword="true"/> when the record is safe to write.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="baseline"/> is <see langword="null"/>.</exception>
    public static bool TryProject(
        CharacterRecord baseline,
        in SimulationSnapshot snapshot,
        DateTimeOffset updatedAt,
        out CharacterRecord record,
        out string errorCode,
        long? playedTicks = null)
    {
        ArgumentNullException.ThrowIfNull(baseline);

        record = baseline;
        errorCode = string.Empty;

        if (!TryBuildState(baseline, in snapshot, updatedAt, playedTicks, out var state, out errorCode))
        {
            return false;
        }

        try
        {
            record = baseline.WithState(state, snapshot.ContentRevision, updatedAt, updatedAt);
            return true;
        }
        catch (ArgumentException)
        {
            // The row invariants reject the document: a class mismatch, a display-name mismatch, or a
            // schema the record does not describe. Never write a row that disagrees with itself.
            errorCode = "persistence.character.projection_invalid";
            return false;
        }
    }

    /// <summary>
    /// Projects a snapshot that differs from an already projected one only in where the character stands:
    /// the record keeps everything it has, so a walking player costs no new lists.
    /// </summary>
    /// <param name="projected">The record the earlier snapshot was projected into.</param>
    /// <param name="snapshot">The newer snapshot.</param>
    /// <param name="updatedAt">The time of the save.</param>
    /// <param name="playedTicks">The character's played time.</param>
    /// <returns>The moved record.</returns>
    public static CharacterRecord ProjectMove(
        CharacterRecord projected,
        in SimulationSnapshot snapshot,
        DateTimeOffset updatedAt,
        long playedTicks)
    {
        ArgumentNullException.ThrowIfNull(projected);

        var placement = snapshot.Position;
        var state = projected.State with
        {
            Zone = snapshot.Zone,
            Map = placement.Map,
            Tile = placement.Tile,
            World = placement.World,
            Facing = placement.Facing,
            PlayedTicks = playedTicks,
        };
        return projected.WithState(state, snapshot.ContentRevision, updatedAt, updatedAt);
    }

    /// <summary>Builds the durable document from the simulated components.</summary>
    private static bool TryBuildState(
        CharacterRecord baseline,
        in SimulationSnapshot snapshot,
        DateTimeOffset updatedAt,
        long? playedTicks,
        out CharacterState state,
        out string errorCode)
    {
        state = baseline.State;
        errorCode = string.Empty;

        var placement = snapshot.Position;
        if (placement.Map.IsEmpty || snapshot.Zone.IsEmpty)
        {
            errorCode = "persistence.character.missing_placement";
            return false;
        }

        if (snapshot.Profile.Class.IsEmpty)
        {
            errorCode = "persistence.character.missing_class";
            return false;
        }

        var name = snapshot.Profile.Name.IsEmpty ? baseline.State.DisplayName : snapshot.Profile.Name.ToString();
        var progression = snapshot.Progression;
        var vitals = snapshot.Vitals;

        if (vitals.MaxHp < 0
            || vitals.MaxMp < 0
            || vitals.Hp < 0
            || vitals.Hp > vitals.MaxHp
            || vitals.Mp < 0
            || vitals.Mp > vitals.MaxMp)
        {
            errorCode = "persistence.character.invalid_vitals";
            return false;
        }

        if (progression.Level < 1)
        {
            errorCode = "persistence.character.invalid_progression";
            return false;
        }

        try
        {
            state = new CharacterState(
                CharacterState.CurrentSchemaVersion,
                snapshot.Zone,
                placement.Map,
                placement.Tile,
                placement.World,
                placement.Facing,
                snapshot.Profile.Class,
                name,
                progression.Level,
                progression.Experience,
                progression.StatPoints,
                new StatBlock(
                    progression.Strength,
                    progression.Endurance,
                    progression.Intelligence,
                    progression.Agility,
                    progression.Will),
                new Vitals(vitals.Hp, vitals.Mp, vitals.MaxHp, vitals.MaxMp),
                ProjectInventory(snapshot.Inventory),
                ProjectEquipment(snapshot.Equipment),
                ProjectHotbar(in snapshot),
                ProjectQuests(snapshot.Quests),
                baseline.State.PartyId,
                playedTicks ?? baseline.State.PlayedTicks,
                updatedAt,
                // An event may have changed the look; a character without one keeps what was saved.
                snapshot.Appearance.Look.IsEmpty ? baseline.State.LookId : snapshot.Appearance.Look.Value,
                ProjectSections(baseline.State.Sections, snapshot.Sections),
                ProjectStats(baseline.State.Stats, snapshot.Stats),
                ProjectCustomEquipment(baseline.State.CustomEquipment, snapshot.CustomEquipment),
                ProjectCustomVitals(baseline.State.CustomVitals, snapshot.CustomVitals),
                snapshot.ActiveStatuses.IsDefaultOrEmpty
                    ? ImmutableArray<ActiveStatusState>.Empty
                    : [.. snapshot.ActiveStatuses.Select(static s => new ActiveStatusState(
                        s.Key, s.Caster, s.RemainingTicks, s.ShieldRemaining, s.Stacks, s.CountsOffline))],
                snapshot.Spells.IsDefaultOrEmpty
                    ? ImmutableArray<SpellState>.Empty
                    : [.. snapshot.Spells.Select(static s => new SpellState(s.SpellId, s.CooldownTicks))]);
            return true;
        }
        catch (ArgumentException)
        {
            errorCode = "persistence.character.invalid_state";
            return false;
        }
    }

    /// <summary>Merges the captured content-defined equipment slots over the durable ones.</summary>
    /// <param name="durable">The custom slots the loaded record carried.</param>
    /// <param name="captured">The custom slots the simulation captured this tick.</param>
    /// <returns>
    /// The worn captured slots plus any durable slot whose key and copy the capture does not list, because the
    /// loaded content no longer defines it.
    /// </returns>
    internal static ImmutableArray<CustomEquipmentSlotState> ProjectCustomEquipment(
        ImmutableArray<CustomEquipmentSlotState> durable,
        ImmutableArray<CryBits.Contracts.Modules.EquipmentSaveSlot> captured)
    {
        if (durable.IsEmpty && captured.IsEmpty)
        {
            return ImmutableArray<CustomEquipmentSlotState>.Empty;
        }

        var capturedKeys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < captured.Length; index++)
        {
            capturedKeys.Add(captured[index].SlotKey + "#" + captured[index].Copy.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var merged = new Dictionary<string, CustomEquipmentSlotState>(StringComparer.Ordinal);
        for (var index = 0; index < durable.Length; index++)
        {
            var key = durable[index].SlotKey + "#" + durable[index].Copy.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!capturedKeys.Contains(key))
            {
                merged[key] = durable[index];
            }
        }

        for (var index = 0; index < captured.Length; index++)
        {
            if (captured[index].Item.IsEmpty)
            {
                continue;
            }

            var key = captured[index].SlotKey + "#" + captured[index].Copy.ToString(System.Globalization.CultureInfo.InvariantCulture);
            merged[key] = new CustomEquipmentSlotState(captured[index].SlotKey, captured[index].Copy, captured[index].Item);
        }

        var keys = merged.Keys.ToArray();
        Array.Sort(keys, StringComparer.Ordinal);
        var builder = ImmutableArray.CreateBuilder<CustomEquipmentSlotState>(keys.Length);
        foreach (var key in keys)
        {
            builder.Add(merged[key]);
        }

        return builder.ToImmutable();
    }

    /// <summary>Merges the captured content-defined vital pools over the durable ones by vital key.</summary>
    /// <param name="durable">The vitals the loaded record carried.</param>
    /// <param name="captured">The vitals the simulation captured this tick.</param>
    /// <returns>The merged vitals in key order, keeping a key the loaded content no longer defines.</returns>
    internal static ImmutableArray<CustomVitalState> ProjectCustomVitals(
        ImmutableArray<CustomVitalState> durable,
        ImmutableArray<CryBits.Contracts.Modules.VitalSaveValue> captured)
    {
        if (durable.IsEmpty && captured.IsEmpty)
        {
            return ImmutableArray<CustomVitalState>.Empty;
        }

        var capturedKeys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < captured.Length; index++)
        {
            capturedKeys.Add(captured[index].Key);
        }

        var merged = new Dictionary<string, CustomVitalState>(StringComparer.Ordinal);
        for (var index = 0; index < durable.Length; index++)
        {
            if (!capturedKeys.Contains(durable[index].Key))
            {
                merged[durable[index].Key] = durable[index];
            }
        }

        for (var index = 0; index < captured.Length; index++)
        {
            merged[captured[index].Key] = new CustomVitalState(captured[index].Key, captured[index].Value);
        }

        var keys = merged.Keys.ToArray();
        Array.Sort(keys, StringComparer.Ordinal);
        var builder = ImmutableArray.CreateBuilder<CustomVitalState>(keys.Length);
        foreach (var key in keys)
        {
            builder.Add(merged[key]);
        }

        return builder.ToImmutable();
    }

    /// <summary>Merges the captured content-defined stats over the durable ones by stat key.</summary>
    /// <param name="durable">The stats the loaded record carried.</param>
    /// <param name="captured">The stats the simulation captured this tick.</param>
    /// <returns>The merged stats in key order, keeping a key the loaded content no longer defines.</returns>
    internal static ImmutableArray<StatValueState> ProjectStats(
        ImmutableArray<StatValueState> durable,
        ImmutableArray<CryBits.Contracts.Modules.StatSaveValue> captured)
    {
        if (durable.IsEmpty && captured.IsEmpty)
        {
            return ImmutableArray<StatValueState>.Empty;
        }

        var capturedKeys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < captured.Length; index++)
        {
            capturedKeys.Add(captured[index].Key);
        }

        var merged = new Dictionary<string, StatValueState>(StringComparer.Ordinal);
        for (var index = 0; index < durable.Length; index++)
        {
            if (!capturedKeys.Contains(durable[index].Key))
            {
                merged[durable[index].Key] = durable[index];
            }
        }

        for (var index = 0; index < captured.Length; index++)
        {
            merged[captured[index].Key] = new StatValueState(captured[index].Key, captured[index].Value);
        }

        var keys = merged.Keys.ToArray();
        Array.Sort(keys, StringComparer.Ordinal);
        var builder = ImmutableArray.CreateBuilder<StatValueState>(keys.Length);
        foreach (var key in keys)
        {
            builder.Add(merged[key]);
        }

        return builder.ToImmutable();
    }

    /// <summary>
    /// Merges the captured module sections over the durable ones, keeping every unknown section.
    /// </summary>
    /// <param name="durable">The sections the loaded record carried.</param>
    /// <param name="captured">The sections the simulation captured this tick.</param>
    /// <returns>The merged sections in name order.</returns>
    /// <remarks>
    /// A section the simulation did not capture stays exactly as it was loaded, so removing a module keeps
    /// its data. A captured section replaces the durable one of the same name.
    /// </remarks>
    internal static ImmutableArray<CryBits.Persistence.Models.ModuleSaveSection> ProjectSections(
        ImmutableArray<CryBits.Persistence.Models.ModuleSaveSection> durable,
        ImmutableArray<CryBits.Contracts.Modules.ModuleSaveSection> captured)
    {
        if (durable.IsEmpty && captured.IsEmpty)
        {
            return ImmutableArray<CryBits.Persistence.Models.ModuleSaveSection>.Empty;
        }

        var merged = new Dictionary<string, CryBits.Persistence.Models.ModuleSaveSection>(StringComparer.Ordinal);
        for (var index = 0; index < durable.Length; index++)
        {
            merged[durable[index].Name] = durable[index];
        }

        for (var index = 0; index < captured.Length; index++)
        {
            var section = captured[index];
            merged[section.Name] = new CryBits.Persistence.Models.ModuleSaveSection(
                section.Name,
                section.Version,
                section.Data);
        }

        var names = merged.Keys.ToArray();
        Array.Sort(names, StringComparer.Ordinal);
        var builder = ImmutableArray.CreateBuilder<CryBits.Persistence.Models.ModuleSaveSection>(names.Length);
        foreach (var name in names)
        {
            builder.Add(merged[name]);
        }

        return builder.ToImmutable();
    }

    /// <summary>Copies the occupied inventory slots into the durable sparse form.</summary>
    internal static ImmutableArray<InventorySlotState> ProjectInventory(InventoryState inventory)
    {
        var slots = inventory.Slots;
        var builder = ImmutableArray.CreateBuilder<InventorySlotState>(inventory.UsedSlotCount);

        for (var index = 0; index < slots.Length; index++)
        {
            var stack = slots[index];

            if (!stack.IsEmpty)
            {
                builder.Add(new InventorySlotState(index, stack.Item, stack.Amount));
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>Copies the worn equipment slots into the durable sparse form.</summary>
    internal static ImmutableArray<EquipmentSlotState> ProjectEquipment(EquipmentState equipment)
    {
        var slots = equipment.Slots;
        var builder = ImmutableArray.CreateBuilder<EquipmentSlotState>(equipment.UsedSlotCount);

        for (var index = 0; index < EquipmentSlotCatalog.BuiltInCapacity; index++)
        {
            var stack = slots[index];

            if (!stack.IsEmpty)
            {
                builder.Add(new EquipmentSlotState((EquipmentSlot)index, stack.Item));
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>Copies every accepted or finished quest slot into the durable sparse form.</summary>
    internal static ImmutableArray<QuestSlotState> ProjectQuests(QuestLog quests)
    {
        var builder = ImmutableArray.CreateBuilder<QuestSlotState>();

        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            var entry = quests[slot];
            if (entry.Quest.IsEmpty)
            {
                continue;
            }

            builder.Add(new QuestSlotState(
                slot,
                entry.Quest,
                entry.Kills0,
                entry.Kills1,
                entry.Kills2,
                entry.Kills3,
                entry.Done));
        }

        return builder.ToImmutable();
    }

    /// <summary>Copies the bound hotbar slots into the durable sparse form.</summary>
    private static ImmutableArray<HotbarSlotState> ProjectHotbar(in SimulationSnapshot snapshot)
    {
        var hotbar = snapshot.Hotbar;
        var slots = hotbar.Slots;
        var builder = ImmutableArray.CreateBuilder<HotbarSlotState>(hotbar.UsedSlotCount);

        for (var index = 0; index < slots.Length; index++)
        {
            var slot = slots[index];

            if (!slot.IsEmpty)
            {
                builder.Add(new HotbarSlotState(index, slot.Item, slot.Type == CryBits.Contracts.Components.SlotType.Spell));
            }
        }

        return builder.ToImmutable();
    }
}
