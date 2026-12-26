using CryBits.Content.Serialization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Bundles;

/// <summary>
/// Encodes the definitions, rules, localization, UI, metadata, and maps sections.
/// </summary>
/// <remarks>
/// <para>
/// Every section is a compiler-owned binary container with a magic, a version, and fixed field order.
/// Collections are written in the canonical order of the content model — definitions and maps by
/// identity, localization by locale then key, UI documents by identity, chunks by manifest order — so
/// two compiles of one snapshot produce identical payloads.
/// </para>
/// <para>
/// No section stores a path, timestamp, machine name, or culture-dependent text. Display text appears
/// only as the authored localization value it is.
/// </para>
/// </remarks>
internal static class ContentSectionWriters
{
    private const uint DefinitionsMagic = 0x46454443; // "CDEF"
    private const uint RulesMagic = 0x4C555243; // "CRUL"
    private const uint LocalizationMagic = 0x434F4C43; // "CLOC"
    private const uint UiMagic = 0x44495543; // "CUID"
    private const uint UiFilesMagic = 0x46495543; // "CUIF"
    private const uint MapsMagic = 0x50414D43; // "CMAP"
    private const uint MetadataMagic = 0x54454D43; // "CMET"

    /// <summary>Writes the definitions section: a header, then the records as JSON.</summary>
    internal static byte[] WriteDefinitions(DefinitionSet definitions, EffectRegistry? effects = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        var output = new ArrayBufferWriter<byte>(64 * 1024);
        BinaryPrimitives.WriteUInt32LittleEndian(output.GetSpan(4), DefinitionsMagic);
        output.Advance(4);
        BinaryPrimitives.WriteUInt16LittleEndian(output.GetSpan(2), 9);
        output.Advance(2);
        BinaryPrimitives.WriteUInt16LittleEndian(output.GetSpan(2), 0);
        output.Advance(2);
        DefinitionSetJson.Write(output, definitions, effects);
        return output.WrittenSpan.ToArray();
    }

    /// <summary>Encodes the game rules section.</summary>
    /// <param name="rules">The rule set.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteRules(GameRules rules)
    {
        var writer = new SectionWriter(128);
        writer.WriteUInt32(RulesMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);

        writer.WriteInt32(rules.Movement.WalkUnitsPerTick);
        writer.WriteInt32(rules.Movement.RunUnitsPerTick);
        writer.WriteInt32(rules.Movement.DiagonalCostNumerator);
        writer.WriteInt32(rules.Movement.DiagonalCostDenominator);
        writer.WriteInt32(rules.Combat.BaseDamage);
        writer.WriteInt32(rules.Combat.DefenseScale);
        writer.WriteInt32(rules.Combat.CriticalChancePerMille);
        writer.WriteInt32(rules.Combat.CriticalMultiplierPerMille);
        writer.WriteInt32(rules.Combat.AttackCooldownTicks);
        writer.WriteInt32(rules.Combat.AttackRangeTiles);
        writer.WriteString(rules.Combat.DamageFormula ?? string.Empty);
        writer.WriteBool(rules.Combat.EnableAccuracy);
        writer.WriteInt32(rules.Combat.BaseHitChancePerMille);
        writer.WriteBool(rules.Combat.EnableDodge);
        writer.WriteInt32(rules.Combat.DodgePerAgilityPerMille);
        writer.WriteBool(rules.Combat.EnableBlock);
        writer.WriteInt32(rules.Combat.BlockChancePerMille);
        writer.WriteInt32(rules.Combat.BlockReductionPerMille);
        writer.WriteInt32(rules.Combat.RandomSpreadPerMille);
        writer.WriteInt32(rules.Combat.BackAttackBonusPerMille);
        writer.WriteInt32(rules.Combat.LevelDifferenceScalePerMille);
        writer.WriteInt32(rules.Combat.MinimumDamage);
        writer.WriteInt32(rules.Combat.ArmorPenetrationPerMille);
        writer.WriteInt32(rules.Vitals.RegenIntervalTicks);
        writer.WriteInt32(rules.Vitals.HpPerRegen);
        writer.WriteInt32(rules.Vitals.MpPerRegen);
        writer.WriteInt32(rules.Progression.BaseExperience);
        writer.WriteInt32(rules.Progression.ExperienceGrowthPerMille);
        writer.WriteInt32(rules.Progression.MaxLevel);
        writer.WriteInt32(rules.Progression.StatPointsPerLevel);
        writer.WriteInt32(rules.Progression.PartySharePercent);
        writer.WriteInt32(rules.Progression.LevelDifferenceScalePercent);
        writer.WriteInt32(rules.Progression.ExperienceBonusPerMille);
        writer.WriteInt32(rules.Progression.PartyBonusPerMemberPerMille);
        writer.WriteInt32(rules.Loot.GlobalChanceMultiplierPerMille);
        writer.WriteInt32(rules.Shops.BuyMultiplierPerMille);
        writer.WriteInt32(rules.Shops.SellMultiplierPerMille);
        writer.WriteInt32(rules.TileSize);
        writer.WriteBool(rules.FairPlay.PlayersCanFight);
        writer.WriteBool(rules.FairPlay.PartyCanHurt);
        writer.WriteInt32(rules.FairPlay.ProtectedBelowLevel);
        writer.WriteInt32(rules.FairPlay.ProtectionSeconds);
        writer.WriteInt32(rules.FairPlay.CombatSeconds);
        writer.WriteInt32(rules.FairPlay.LootOwnerSeconds);
        writer.WriteInt32(rules.FairPlay.DropOwnerSeconds);
        writer.WriteInt32(rules.FairPlay.GroundSeconds);
        writer.WriteInt32(rules.FairPlay.MaxGroundItems);
        writer.WriteInt32(rules.FairPlay.PlayerCombatSeconds);
        writer.WriteBool(rules.FairPlay.LingerInCombat);
        writer.WriteBool(rules.FairPlay.TradeInCombat);
        writer.WriteBool(rules.FairPlay.EquipInCombat);
        writer.WriteBool(rules.FairPlay.UseItemsInCombat);
        writer.WriteBool(rules.FairPlay.TeleportInCombat);
        writer.WriteBool(rules.FairPlay.RegenInCombat);
        writer.WriteInt32(rules.FairPlay.MaxLevelDifference);
        writer.WriteInt32(rules.FairPlay.PlayerDamagePercent);
        writer.WriteBool(rules.FairPlay.ProtectWhileBusy);
        writer.WriteInt32(rules.Clock.DayMinutes);
        writer.WriteInt32(rules.Clock.StartHour);
        writer.WriteInt32(rules.Clock.DawnHour);
        writer.WriteInt32(rules.Clock.DuskHour);
        writer.WriteInt32(rules.Clock.NightDarkness);
        writer.WriteInt32(rules.Death.ExperiencePercent);
        writer.WriteInt32(rules.Death.RespawnSeconds);
        writer.WriteInt32(rules.Death.ProtectedBelowLevel);
        writer.WriteBool(rules.Map.ShowEnemies);
        writer.WriteInt32(rules.Sizes.BagSlots);
        writer.WriteInt32(rules.Sizes.HotbarSlots);
        writer.WriteInt32(rules.Sizes.QuestSlots);
        return writer.ToArray();
    }

    /// <summary>Encodes the localization section.</summary>
    /// <param name="localization">The localization set.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteLocalization(LocalizationSet localization)
    {
        ArgumentNullException.ThrowIfNull(localization);

        var writer = new SectionWriter(1024);
        writer.WriteUInt32(LocalizationMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteString(localization.FallbackLocale);
        writer.WriteUInt32(checked((uint)localization.SortedLocales.Length));

        foreach (var locale in localization.SortedLocales)
        {
            var catalog = localization.Locales[locale];
            writer.WriteString(locale);
            writer.WriteUInt32(checked((uint)catalog.Count));
            foreach (var entry in catalog.EntriesSortedByKey)
            {
                writer.WriteString(entry.Key.Value);
                writer.WriteString(entry.Value);
            }
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the UI documents section.</summary>
    /// <param name="documents">The canonical documents in identity order.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteUiDocuments(IEnumerable<Authoring.UiDocumentLoader.UiDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var ordered = new List<Authoring.UiDocumentLoader.UiDocument>(documents);
        ordered.Sort(static (left, right) => left.Id.CompareTo(right.Id));

        var writer = new SectionWriter(1024);
        writer.WriteUInt32(UiMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)ordered.Count));
        foreach (var document in ordered)
        {
            writer.WriteGuid(document.Id);
            writer.WriteUInt32(checked((uint)document.Payload.Length));
            writer.WriteBytes(document.Payload);
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the client-only Gum interface files section.</summary>
    /// <param name="files">The interface files, in any order.</param>
    /// <returns>The canonical payload with files in ascending path order.</returns>
    internal static byte[] WriteUiFiles(IEnumerable<Authoring.UiProjectLoader.UiFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var ordered = new List<Authoring.UiProjectLoader.UiFile>(files);
        ordered.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));

        var writer = new SectionWriter(4096);
        writer.WriteUInt32(UiFilesMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)ordered.Count));
        foreach (var file in ordered)
        {
            writer.WriteString(file.Path);
            writer.WriteUInt32(checked((uint)file.Payload.Length));
            writer.WriteBytes(file.Payload);
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the section that carries the definitions modules add.</summary>
    /// <param name="documents">The definitions, already in canonical order.</param>
    internal static byte[] WriteModuleDefinitions(ImmutableArray<ModuleDefinitionDocument> documents)
    {
        var writer = new SectionWriter(1024);
        writer.WriteUInt32(0x46444D43); // "CMDF"
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)documents.Length));
        foreach (var document in documents)
        {
            writer.WriteString(document.Type);
            writer.WriteString(document.File);
            writer.WriteUInt32(checked((uint)document.Json.Length));
            writer.WriteBytes(document.Json.AsSpan());
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the maps section.</summary>
    /// <param name="maps">The published maps in identity order.</param>
    /// <param name="payloads">The encoded chunk payloads keyed by map identity.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteMaps(
        IEnumerable<MapContent> maps,
        IReadOnlyDictionary<MapId, ImmutableArray<Maps.CompiledMapChunk>> payloads)
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(payloads);

        var ordered = new List<MapContent>(maps);
        ordered.Sort(static (left, right) => left.Definition.Id.CompareTo(right.Definition.Id));

        var writer = new SectionWriter(4096);
        writer.WriteUInt32(MapsMagic);
        writer.WriteUInt16(5);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)ordered.Count));

        foreach (var map in ordered)
        {
            var definition = map.Definition;
            writer.WriteGuid(definition.Id.Value);
            writer.WriteGuid(definition.Zone.Value);
            writer.WriteString(definition.Name.Value);
            writer.WriteInt32(definition.Bounds.X);
            writer.WriteInt32(definition.Bounds.Y);
            writer.WriteInt32(definition.Bounds.Width);
            writer.WriteInt32(definition.Bounds.Height);
            writer.WriteByte((byte)definition.FightRule);
            writer.WriteByte((byte)definition.Copy.Kind);
            writer.WriteBool(definition.Copy.ResetSeconds.HasValue);
            writer.WriteInt32(definition.Copy.ResetSeconds ?? 0);
            writer.WriteBool(definition.Death.ExperiencePercent.HasValue);
            writer.WriteInt32(definition.Death.ExperiencePercent ?? 0);
            writer.WriteBool(definition.Death.Respawn.HasValue);
            if (definition.Death.Respawn is { } respawn)
            {
                writer.WriteGuid(respawn.Map.Value);
                writer.WriteInt32(respawn.Position.X);
                writer.WriteInt32(respawn.Position.Y);
                writer.WriteByte((byte)respawn.Facing);
            }

            writer.WriteBool(definition.Minimap.Enabled);
            WriteOptionalGuid(writer, definition.Minimap.Picture?.Value);
            writer.WriteBool(definition.Minimap.Fog);

            WriteOptionalGuid(writer, definition.Environment.Music?.Value);
            writer.WriteInt32(definition.Environment.Darkness);
            WriteOptionalGuid(writer, definition.Environment.Weather?.Value);
            WriteOptionalGuid(writer, definition.Environment.FogTexture?.Value);
            writer.WriteInt32(definition.Environment.WeatherChance);
            writer.WriteInt32(definition.Environment.FogOpacity);
            writer.WriteBool(definition.Environment.Indoors);
            WriteOptionalGuid(writer, definition.Environment.AmbientSound?.Value);
            WriteOptionalGuid(writer, definition.Environment.StepSound?.Value);

            writer.WriteUInt32(checked((uint)definition.AssetPalette.Length));
            foreach (var id in definition.AssetPalette)
            {
                writer.WriteGuid(id.Value);
            }

            writer.WriteUInt32(checked((uint)definition.Spawns.Length));
            foreach (var spawn in definition.Spawns)
            {
                writer.WriteInt32(spawn.Id);
                writer.WriteInt32(spawn.Position.X);
                writer.WriteInt32(spawn.Position.Y);
                writer.WriteByte((byte)spawn.Facing);
                writer.WriteByte((byte)spawn.Kind);
            }

            writer.WriteUInt32(checked((uint)definition.Npcs.Length));
            foreach (var placement in definition.Npcs)
            {
                writer.WriteGuid(placement.Npc.Value);
                writer.WriteInt32(placement.Position.X);
                writer.WriteInt32(placement.Position.Y);
                writer.WriteInt32(placement.RespawnSeconds);
                writer.WriteBool(placement.World is not null);
                if (placement.World is { } world)
                {
                    writer.WriteInt32(world.X);
                    writer.WriteInt32(world.Y);
                }

                writer.WriteBool(placement.NightPosition is not null);
                if (placement.NightPosition is { } night)
                {
                    writer.WriteInt32(night.X);
                    writer.WriteInt32(night.Y);
                }

                writer.WriteInt32(placement.Radius);
                writer.WriteInt32(placement.Count);
                writer.WriteInt32(placement.NightCount ?? -1);
                writer.WriteInt32(placement.Weight);
                writer.WriteUInt32(checked((uint)placement.Others.Length));
                foreach (var other in placement.Others)
                {
                    writer.WriteGuid(other.Npc.Value);
                    writer.WriteInt32(other.Weight);
                }
            }

            writer.WriteUInt32(checked((uint)definition.Events.Length));
            foreach (var placement in definition.Events)
            {
                writer.WriteGuid(placement.Key);
                writer.WriteGuid(placement.Event.Value);
                writer.WriteInt32(placement.Position.X);
                writer.WriteInt32(placement.Position.Y);
                writer.WriteByte((byte)placement.Width);
                writer.WriteByte((byte)placement.Height);
            }

            writer.WriteUInt32(checked((uint)definition.Warps.Length));
            foreach (var warp in definition.Warps)
            {
                writer.WriteInt32(warp.From.X);
                writer.WriteInt32(warp.From.Y);
                writer.WriteGuid(warp.Target.Map.Value);
                writer.WriteInt32(warp.Target.Position.X);
                writer.WriteInt32(warp.Target.Position.Y);
                writer.WriteByte((byte)warp.Target.Facing);
                writer.WriteString(ConditionJson.SerializeList(warp.Conditions));
            }

            writer.WriteUInt32(checked((uint)definition.Areas.Length));
            foreach (var area in definition.Areas)
            {
                writer.WriteInt32(area.Id);
                writer.WriteByte((byte)area.Kind);
                writer.WriteInt32(area.Rect.X);
                writer.WriteInt32(area.Rect.Y);
                writer.WriteInt32(area.Rect.Width);
                writer.WriteInt32(area.Rect.Height);
                writer.WriteBool(area.Name is not null);
                if (area.Name is { } areaName)
                {
                    writer.WriteString(areaName);
                }

                writer.WriteBool(area.Trigger is not null);
                if (area.Trigger is { } trigger)
                {
                    writer.WriteString(trigger);
                }

                writer.WriteBool(area.Warp is not null);
                if (area.Warp is { } warp)
                {
                    writer.WriteGuid(warp.Map.Value);
                    writer.WriteInt32(warp.Position.X);
                    writer.WriteInt32(warp.Position.Y);
                    writer.WriteByte((byte)warp.Facing);
                }

                writer.WriteString(ConditionJson.SerializeList(area.Conditions));
            }

            writer.WriteInt32(definition.Revision);

            var chunks = payloads.TryGetValue(definition.Id, out var value) ? value : [];
            writer.WriteUInt32(checked((uint)chunks.Length));
            foreach (var chunk in chunks)
            {
                writer.WriteInt32(chunk.Coord.X);
                writer.WriteInt32(chunk.Coord.Y);
                writer.WriteUInt32(checked((uint)chunk.Payload.Length));
                writer.WriteBytes(chunk.Payload);
            }
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the bundle metadata section.</summary>
    /// <param name="metadata">The metadata to encode.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteMetadata(BundleMetadata metadata)
    {
        var writer = new SectionWriter(256);
        writer.WriteUInt32(MetadataMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteInt32(metadata.SchemaVersion);
        writer.WriteUInt16(checked((ushort)metadata.FormatVersion));
        writer.WriteUInt16(0);
        writer.WriteString(metadata.CompilerId);
        writer.WriteUInt32(checked((uint)metadata.ClassCount));
        writer.WriteUInt32(checked((uint)metadata.ItemCount));
        writer.WriteUInt32(checked((uint)metadata.NpcCount));
        writer.WriteUInt32(checked((uint)metadata.ShopCount));
        writer.WriteUInt32(checked((uint)metadata.TilesetCount));
        writer.WriteUInt32(checked((uint)metadata.MapCount));
        writer.WriteUInt32(checked((uint)metadata.AssetCount));
        writer.WriteUInt32(checked((uint)metadata.PageCount));
        writer.WriteUInt32(checked((uint)metadata.FontCount));
        writer.WriteUInt32(checked((uint)metadata.LocaleCount));
        writer.WriteUInt32(checked((uint)metadata.UiDocumentCount));
        writer.WriteUInt32(checked((uint)metadata.ErrorCount));
        writer.WriteUInt32(checked((uint)metadata.WarningCount));
        return writer.ToArray();
    }

    private static void WriteOptionalGuid(SectionWriter writer, Guid? value)
    {
        writer.WriteBool(value is not null);
        writer.WriteGuid(value ?? Guid.Empty);
    }
}

/// <summary>The deterministic metadata recorded in a bundle.</summary>
/// <param name="SchemaVersion">The content schema version.</param>
/// <param name="FormatVersion">The content bundle format version.</param>
/// <param name="CompilerId">The stable compiler identifier.</param>
/// <param name="ClassCount">The number of classes.</param>
/// <param name="ItemCount">The number of items.</param>
/// <param name="NpcCount">The number of NPCs.</param>
/// <param name="ShopCount">The number of shops.</param>
/// <param name="TilesetCount">The number of tilesets.</param>
/// <param name="MapCount">The number of maps.</param>
/// <param name="AssetCount">The number of compiled assets.</param>
/// <param name="PageCount">The number of atlas pages.</param>
/// <param name="FontCount">The number of compiled fonts.</param>
/// <param name="LocaleCount">The number of locales.</param>
/// <param name="UiDocumentCount">The number of UI documents.</param>
/// <param name="ErrorCount">The number of error diagnostics.</param>
/// <param name="WarningCount">The number of deduplicated warning diagnostics.</param>
/// <remarks>
/// The metadata deliberately records no strict-mode flag: the bundle bytes are a function of the
/// authored content and the compiled assets only, so compiling the same workspace in strict and
/// non-strict mode cannot produce two different artifacts.
/// </remarks>
internal sealed record BundleMetadata(
    int SchemaVersion,
    int FormatVersion,
    string CompilerId,
    int ClassCount,
    int ItemCount,
    int NpcCount,
    int ShopCount,
    int TilesetCount,
    int MapCount,
    int AssetCount,
    int PageCount,
    int FontCount,
    int LocaleCount,
    int UiDocumentCount,
    int ErrorCount,
    int WarningCount);
