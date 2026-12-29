using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Variables;
using CryBits.Persistence.Records;

namespace CryBits.Server.Saving;

/// <summary>
/// Puts what one tick captured onto the record the session loaded, which carries the identity, the version
/// and everything the capture does not list.
/// </summary>
/// <remarks>Runs on the tick thread: no I/O and no clock. It names no saved component.</remarks>
public static class CharacterSaves
{
    /// <summary>Builds the record to write.</summary>
    /// <param name="baseline">The record the session loaded or last built.</param>
    /// <param name="save">What the tick captured.</param>
    /// <param name="updatedAt">The time of the save.</param>
    /// <param name="playedTicks">The character's played time.</param>
    /// <param name="record">The record to write, or the baseline when refused.</param>
    /// <param name="errorCode">Why it was refused.</param>
    /// <returns><see langword="false"/> when the capture would write a row that breaks a durable invariant.</returns>
    public static bool TryApply(
        CharacterRecord baseline,
        in CharacterSave save,
        DateTimeOffset updatedAt,
        long playedTicks,
        out CharacterRecord record,
        out string errorCode
    )
    {
        record = baseline;
        errorCode = string.Empty;
        if (save.Position.Map.IsEmpty || save.Zone.IsEmpty)
        {
            errorCode = "persistence.character.missing_placement";
            return false;
        }

        if (save.Profile.Class.IsEmpty)
        {
            errorCode = "persistence.character.missing_class";
            return false;
        }

        try
        {
            var stored = baseline.State;
            var state = new CharacterState(
                save.Zone,
                save.Position.Map,
                save.Position.World,
                save.Position.Facing,
                save.Profile.Class,
                save.Profile.Name.IsEmpty ? stored.DisplayName : save.Profile.Name.ToString(),
                save.Level,
                CharacterGoods.Bag(save.Inventory),
                CharacterGoods.Worn(save.Equipment),
                playedTicks,
                updatedAt,
                Sections(stored.Sections, save.Sections),
                CharacterGoods.CustomWorn(stored.CustomEquipment, save.CustomEquipment),
                stored.Owed,
                save.Position.Floor
            );
            record = baseline.WithState(state, save.ContentRevision, updatedAt, updatedAt);
            return true;
        }
        catch (ArgumentException)
        {
            errorCode = "persistence.character.invalid_state";
            return false;
        }
    }

    /// <summary>A save that differs from an applied one only in where the character stands.</summary>
    public static CharacterRecord Move(
        CharacterRecord applied,
        in CharacterSave save,
        DateTimeOffset updatedAt,
        long playedTicks
    ) =>
        applied.WithState(
            applied.State with
            {
                Zone = save.Zone,
                Map = save.Position.Map,
                World = save.Position.World,
                Facing = save.Position.Facing,
                Floor = save.Position.Floor,
                PlayedTicks = playedTicks,
            },
            save.ContentRevision,
            updatedAt,
            updatedAt
        );

    private static readonly HashSet<string> ReplacedSections =
    [
        with(StringComparer.Ordinal),
        VariableStore.CharacterSectionName,
        MapNotesStore.SectionNameValue,
        ExploredStore.SectionNameValue,
        QuestHistoryStore.SectionNameValue,
        CutsceneHistoryStore.SectionNameValue,
        ChatCooldownStore.SectionNameValue,
        EventStateStore.SectionNameValue,
    ];

    // A stored section nothing captured stays, so removing a module keeps its data. So does a property of a
    // stored object that the component no longer writes, such as a stat the content no longer defines.
    private static ImmutableArray<StoredModuleSection> Sections(
        ImmutableArray<StoredModuleSection> stored,
        ImmutableArray<ModuleSaveSection> captured
    )
    {
        var merged = stored.ToDictionary(section => section.Name, StringComparer.Ordinal);
        foreach (var section in captured)
        {
            var data = section.Data;
            // Key-value stores keep their own unread data, and removed entries must stay removed.
            if (
                !ReplacedSections.Contains(section.Name)
                && merged.TryGetValue(section.Name, out var old)
                && !string.Equals(old.Data, data, StringComparison.Ordinal)
            )
            {
                data = Keep(old.Data, data);
            }

            merged[section.Name] = new StoredModuleSection(section.Name, section.Version, data);
        }

        return [.. merged.Values];
    }

    private static string Keep(string stored, string captured)
    {
        try
        {
            return
                JsonNode.Parse(stored) is JsonObject old
                && JsonNode.Parse(captured) is JsonObject next
                && Keep(old, next)
                ? next.ToJsonString()
                : captured;
        }
        catch (JsonException)
        {
            return captured;
        }
    }

    /// <summary>Copies onto <paramref name="next"/> what only <paramref name="old"/> has.</summary>
    private static bool Keep(JsonObject old, JsonObject next)
    {
        var kept = false;
        foreach (var (name, value) in old)
        {
            if (!next.TryGetPropertyValue(name, out var written))
            {
                next[name] = value?.DeepClone();
                kept = true;
            }
            else if (value is JsonObject oldChild && written is JsonObject nextChild)
            {
                kept |= Keep(oldChild, nextChild);
            }
        }

        return kept;
    }
}
