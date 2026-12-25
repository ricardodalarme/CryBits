using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using System.Collections.Immutable;
using System.Text.Json;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Maps authoring DTOs to the immutable content definitions.
/// </summary>
/// <remarks>
/// <para>
/// Mapping is the only place an authoring string becomes a typed value. Constructors of the content
/// model still enforce their own invariants, so a value such as a negative potion duration is caught
/// per entry and reported as an <c>content.compile.invalid-value</c> diagnostic instead of stopping
/// the compile.
/// </para>
/// <para>
/// A definition whose identity is missing or malformed is not produced, because the typed catalogs
/// reject empty identities. Every other field is still read so one compile reports every problem.
/// </para>
/// </remarks>
internal static class DefinitionMapper
{
    /// <summary>The definitions produced by one authoring document.</summary>
    /// <param name="Classes">The mapped classes.</param>
    /// <param name="Items">The mapped items.</param>
    /// <param name="Npcs">The mapped NPCs.</param>
    /// <param name="Shops">The mapped shops.</param>
    /// <param name="Tilesets">The mapped tilesets.</param>
    /// <param name="Dialogues">The mapped dialogues.</param>
    /// <param name="Quests">The mapped quests.</param>
    /// <param name="Stats">The mapped stats.</param>
    /// <param name="Vitals">The mapped vitals.</param>
    /// <param name="EquipmentSlots">The mapped equipment slots.</param>
    /// <param name="ItemCategories">The mapped item categories.</param>
    /// <param name="DamageTypes">The mapped damage types.</param>
    /// <param name="Rarities">The mapped rarities.</param>
    /// <param name="Weathers">The mapped weathers.</param>
    /// <param name="Variables">The mapped variables.</param>
    /// <param name="Statuses">The mapped statuses.</param>
    /// <param name="Spells">The mapped spells.</param>
    /// <param name="LootTables">The mapped loot tables.</param>
    /// <param name="VisualEffects">The mapped visual effects.</param>
    /// <param name="Events">The mapped map events.</param>
    internal readonly record struct Definitions(
        List<ClassDefinition> Classes,
        List<ItemDefinition> Items,
        List<NpcDefinition> Npcs,
        List<ShopDefinition> Shops,
        List<TilesetDefinition> Tilesets,
        List<DialogueDefinition> Dialogues,
        List<QuestDefinition> Quests,
        List<StatDefinition> Stats,
        List<VitalDefinition> Vitals,
        List<EquipmentSlotDefinition> EquipmentSlots,
        List<ItemCategoryDefinition> ItemCategories,
        List<DamageTypeDefinition> DamageTypes,
        List<RarityDefinition> Rarities,
        List<WeatherDefinition> Weathers,
        List<VariableDefinition> Variables,
        List<StatusDefinition> Statuses,
        List<SpellDefinition> Spells,
        List<LootTableDefinition> LootTables,
        List<EventDefinition> Events,
        List<VisualEffectDefinition> VisualEffects);

    /// <summary>Maps one definition document.</summary>
    /// <param name="relativePath">The root-relative document path.</param>
    /// <param name="document">The parsed document.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <returns>The definitions the document produced.</returns>
    internal static Definitions Map(
        string relativePath,
        DefinitionDocumentDto document,
        CompileDiagnosticBag diagnostics,
        EffectRegistry? effects = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(diagnostics);
        var registry = effects ?? EffectRegistry.BuiltIn;

        var classes = new List<ClassDefinition>(document.Classes?.Count ?? 0);
        var items = new List<ItemDefinition>(document.Items?.Count ?? 0);
        var npcs = new List<NpcDefinition>(document.Npcs?.Count ?? 0);
        var shops = new List<ShopDefinition>(document.Shops?.Count ?? 0);
        var tilesets = new List<TilesetDefinition>(document.Tilesets?.Count ?? 0);

        if (document.Classes is { } classDtos)
        {
            for (var i = 0; i < classDtos.Count; i++)
            {
                var source = CompileSources.Entry(relativePath, FormattableString.Invariant($"classes[{i}]"));
                if (TryMap(source, diagnostics, () => MapClass(classDtos[i], source, diagnostics, registry), out var mapped))
                {
                    classes.Add(mapped);
                }
            }
        }

        if (document.Items is { } itemDtos)
        {
            for (var i = 0; i < itemDtos.Count; i++)
            {
                var source = CompileSources.Entry(relativePath, FormattableString.Invariant($"items[{i}]"));
                if (TryMap(source, diagnostics, () => MapItem(itemDtos[i], source, diagnostics, registry), out var mapped))
                {
                    items.Add(mapped);
                }
            }
        }

        if (document.Npcs is { } npcDtos)
        {
            for (var i = 0; i < npcDtos.Count; i++)
            {
                var source = CompileSources.Entry(relativePath, FormattableString.Invariant($"npcs[{i}]"));
                if (TryMap(source, diagnostics, () => MapNpc(npcDtos[i], source, diagnostics), out var mapped))
                {
                    npcs.Add(mapped);
                }
            }
        }

        if (document.Shops is { } shopDtos)
        {
            for (var i = 0; i < shopDtos.Count; i++)
            {
                var source = CompileSources.Entry(relativePath, FormattableString.Invariant($"shops[{i}]"));
                if (TryMap(source, diagnostics, () => MapShop(shopDtos[i], source, diagnostics), out var mapped))
                {
                    shops.Add(mapped);
                }
            }
        }

        if (document.Tilesets is { } tilesetDtos)
        {
            for (var i = 0; i < tilesetDtos.Count; i++)
            {
                var source = CompileSources.Entry(relativePath, FormattableString.Invariant($"tilesets[{i}]"));
                if (TryMap(source, diagnostics, () => MapTileset(tilesetDtos[i], source, diagnostics), out var mapped))
                {
                    tilesets.Add(mapped);
                }
            }
        }

        var dialogues = new List<DialogueDefinition>(document.Dialogues?.Count ?? 0);
        if (document.Dialogues is { } dialogueDtos)
        {
            for (var i = 0; i < dialogueDtos.Count; i++)
            {
                var source = CompileSources.Entry(relativePath, FormattableString.Invariant($"dialogues[{i}]"));
                if (TryMap(source, diagnostics, () => MapDialogue(dialogueDtos[i], source, diagnostics, registry), out var mapped))
                {
                    dialogues.Add(mapped);
                }
            }
        }

        var quests = new List<QuestDefinition>(document.Quests?.Count ?? 0);
        if (document.Quests is { } questDtos)
        {
            for (var i = 0; i < questDtos.Count; i++)
            {
                var source = CompileSources.Entry(relativePath, FormattableString.Invariant($"quests[{i}]"));
                if (TryMap(source, diagnostics, () => MapQuest(questDtos[i], source, diagnostics), out var mapped))
                {
                    quests.Add(mapped);
                }
            }
        }

        var stats = MapList(document.Stats, relativePath, "stats", diagnostics, MapStat);
        var vitals = MapList(document.Vitals, relativePath, "vitals", diagnostics, MapVital);
        var equipmentSlots = MapList(document.EquipmentSlots, relativePath, "equipmentSlots", diagnostics, MapEquipmentSlot);
        var itemCategories = MapList(document.ItemCategories, relativePath, "itemCategories", diagnostics, MapItemCategory);
        var damageTypes = MapList(document.DamageTypes, relativePath, "damageTypes", diagnostics, MapDamageType);
        var rarities = MapList(document.Rarities, relativePath, "rarities", diagnostics, MapRarity);
        var weathers = MapList(document.Weathers, relativePath, "weathers", diagnostics, MapWeather);
        var variables = MapList(document.Variables, relativePath, "variables", diagnostics, MapVariable);
        var statuses = MapList(document.Statuses, relativePath, "statuses", diagnostics, (dto, src, diag) => MapStatus(dto, src, diag, registry));
        var events = MapList(document.Events, relativePath, "events", diagnostics, (dto, src, diag) => MapEvent(dto, src, diag, registry));
        var spells = MapList(document.Spells, relativePath, "spells", diagnostics, (dto, src, diag) => MapSpell(dto, src, diag, registry));

        return new Definitions(
            classes,
            items,
            npcs,
            shops,
            tilesets,
            dialogues,
            quests,
            stats,
            vitals,
            equipmentSlots,
            itemCategories,
            damageTypes,
            rarities,
            weathers,
            variables,
            statuses,
            spells,
            MapList(document.LootTables, relativePath, "lootTables", diagnostics, MapLootTable),
            events,
            MapList(document.VisualEffects, relativePath, "visualEffects", diagnostics, MapVisualEffect));
    }

    private static List<T> MapList<TDto, T>(
        List<TDto>? dtos,
        string relativePath,
        string field,
        CompileDiagnosticBag diagnostics,
        Func<TDto?, string, CompileDiagnosticBag, T?> map)
        where T : class
    {
        var result = new List<T>(dtos?.Count ?? 0);
        if (dtos is null)
        {
            return result;
        }

        for (var i = 0; i < dtos.Count; i++)
        {
            var source = CompileSources.Entry(relativePath, FormattableString.Invariant($"{field}[{i}]"));
            if (TryMap(source, diagnostics, () => map(dtos[i], source, diagnostics), out var mapped))
            {
                result.Add(mapped);
            }
        }

        return result;
    }

    private static ClassDefinition? MapClass(
        ClassDto? dto,
        string source,
        CompileDiagnosticBag diagnostics,
        EffectRegistry effects)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A class entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var female = AuthoringValues.OptionalGuid(diagnostics, dto.FemaleSprite, source, "femaleSprite");

        return new ClassDefinition
        {
            Id = new ContentId<ClassDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Sprite = new AssetId(AuthoringValues.RequiredGuid(diagnostics, dto.Sprite, source, "sprite")),
            FemaleSprite = female is { } femaleValue ? new AssetId(femaleValue) : null,
            AllowedGenders = AuthoringValues.Enum<Gender>(diagnostics, dto.AllowedGenders, source, "allowedGenders"),
            BaseStats = new StatBlock(
                AuthoringValues.Int(diagnostics, dto.BaseStats?.Strength, source, "baseStats.strength"),
                AuthoringValues.Int(diagnostics, dto.BaseStats?.Endurance, source, "baseStats.endurance"),
                AuthoringValues.Int(diagnostics, dto.BaseStats?.Intelligence, source, "baseStats.intelligence"),
                AuthoringValues.Int(diagnostics, dto.BaseStats?.Agility, source, "baseStats.agility"),
                AuthoringValues.Int(diagnostics, dto.BaseStats?.Will, source, "baseStats.will")),
            BaseVitals = MapVitals(diagnostics, dto.BaseVitals, source, "baseVitals"),
            StartingItems = MapStartingItems(diagnostics, dto.StartingItems, source),
            StartMap = new MapId(AuthoringValues.RequiredGuid(diagnostics, dto.StartMap, source, "startMap")),
            StartPosition = MapPosition(diagnostics, dto.StartPosition, source, "startPosition"),
            StartDirection = AuthoringValues.Enum<Direction>(diagnostics, dto.StartDirection, source, "startDirection"),
            Looks = MapLooks(diagnostics, dto.Looks, source),
            Resistances = MapResistances(diagnostics, dto.Resistances, source),
            Modifiers = MapModifiers(diagnostics, dto.Modifiers, source),
            StatModifiers = MapStatModifiers(diagnostics, dto.StatModifiers, source),
            Locked = dto.Locked ?? false,
            ParentClass = OptionalId<ClassDefinition>(diagnostics, dto.ParentClass, source, "parentClass"),
            RequiredLevel = dto.RequiredLevel ?? 0,
            KeepLevelOnChange = dto.KeepLevelOnChange ?? true,
            ResetStatsOnChange = dto.ResetStatsOnChange ?? false,
            StatPointsPerLevel = dto.StatPointsPerLevel,
            ExperienceFormula = AuthoringValues.OptionalText(dto.ExperienceFormula),
            ExperienceTable = dto.ExperienceTable is { } table ? [.. table] : [],
            LevelRewards = MapLevelRewards(diagnostics, dto.LevelRewards, source, effects),
        };
    }

    private static System.Collections.Immutable.ImmutableArray<LevelRewardDefinition> MapLevelRewards(
        CompileDiagnosticBag diagnostics,
        List<LevelRewardDto>? rewards,
        string source,
        EffectRegistry effects)
    {
        if (rewards is null)
        {
            return [];
        }

        var builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<LevelRewardDefinition>(rewards.Count);
        for (var index = 0; index < rewards.Count; index++)
        {
            var at = FormattableString.Invariant($"{source} levelRewards[{index}]");
            builder.Add(new LevelRewardDefinition
            {
                Level = AuthoringValues.Int(diagnostics, rewards[index]?.Level, at, "level"),
                StatPoints = rewards[index]?.StatPoints ?? 0,
                Effects = MapEffects(diagnostics, rewards[index]?.Effects, at, effects),
            });
        }

        return builder.ToImmutable();
    }

    private static StatDefinition? MapStat(StatDto? dto, string source, CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A stat entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var icon = AuthoringValues.OptionalGuid(diagnostics, dto.Icon, source, "icon");
        return new StatDefinition
        {
            Id = new ContentId<StatDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = AuthoringValues.Text(diagnostics, dto.Key, source, "key"),
            ShortName = ToKey(AuthoringValues.OptionalText(dto.ShortName)),
            Icon = icon is { } iconValue ? new AssetId(iconValue) : null,
            Minimum = dto.Minimum ?? 0,
            Maximum = dto.Maximum ?? 9999,
            StartingValue = dto.StartingValue ?? 0,
            Spendable = dto.Spendable ?? true,
            Formula = AuthoringValues.OptionalText(dto.Formula),
            SortOrder = dto.SortOrder ?? 0,
        };
    }

    private static VitalDefinition? MapVital(VitalDto? dto, string source, CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A vital entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var icon = AuthoringValues.OptionalGuid(diagnostics, dto.Icon, source, "icon");
        return new VitalDefinition
        {
            Id = new ContentId<VitalDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = AuthoringValues.Text(diagnostics, dto.Key, source, "key"),
            ShortName = ToKey(AuthoringValues.OptionalText(dto.ShortName)),
            Icon = icon is { } iconValue ? new AssetId(iconValue) : null,
            Color = MapColor(diagnostics, dto.Color, source),
            Maximum = dto.Maximum ?? 100,
            StartingAmount = dto.StartingAmount ?? 100,
            AtZero = AuthoringValues.Enum<VitalZeroBehaviour>(
                diagnostics,
                dto.AtZero ?? nameof(VitalZeroBehaviour.Nothing),
                source,
                "atZero"),
            ZeroEventKey = AuthoringValues.OptionalText(dto.ZeroEventKey),
            CombatRegen = MapRegen(diagnostics, dto.CombatRegen, source, "combatRegen"),
            RestingRegen = MapRegen(diagnostics, dto.RestingRegen, source, "restingRegen"),
            MovingRegen = MapRegen(diagnostics, dto.MovingRegen, source, "movingRegen"),
            DecayAmount = dto.DecayAmount ?? 0,
            DecayIntervalTicks = dto.DecayIntervalTicks ?? 0,
            SortOrder = dto.SortOrder ?? 0,
        };
    }

    private static VitalRegenRules MapRegen(
        CompileDiagnosticBag diagnostics,
        RegenDto? dto,
        string source,
        string field) =>
        dto is null
            ? VitalRegenRules.None
            : new VitalRegenRules(
                AuthoringValues.Int(diagnostics, dto.Amount ?? 0, source, $"{field}.amount"),
                AuthoringValues.Int(diagnostics, dto.PercentPerMille ?? 0, source, $"{field}.percentPerMille"),
                AuthoringValues.Int(diagnostics, dto.IntervalTicks ?? 0, source, $"{field}.intervalTicks"));

    private static EquipmentSlotDefinition? MapEquipmentSlot(
        EquipmentSlotDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("An equipment slot entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var icon = AuthoringValues.OptionalGuid(diagnostics, dto.Icon, source, "icon");
        var categories = ImmutableArray.CreateBuilder<ContentId<ItemCategoryDefinition>>(dto.Categories?.Count ?? 0);
        for (var index = 0; index < (dto.Categories?.Count ?? 0); index++)
        {
            var categorySource = CompileSources.Entry(source, FormattableString.Invariant($"categories[{index}]"));
            categories.Add(new ContentId<ItemCategoryDefinition>(
                AuthoringValues.RequiredGuid(diagnostics, dto.Categories![index], categorySource, "categories")));
        }

        return new EquipmentSlotDefinition
        {
            Id = new ContentId<EquipmentSlotDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = AuthoringValues.Text(diagnostics, dto.Key, source, "key"),
            ShortName = ToKey(AuthoringValues.OptionalText(dto.ShortName)),
            Icon = icon is { } iconValue ? new AssetId(iconValue) : null,
            Position = dto.Position ?? 0,
            Categories = categories.MoveToImmutable(),
            Copies = dto.Copies ?? 1,
            LookRole = AuthoringValues.Enum<LookLayerRole>(
                diagnostics,
                dto.LookRole ?? nameof(LookLayerRole.Extra),
                source,
                "lookRole"),
            RequiredLevel = dto.RequiredLevel ?? 0,
            RequiredStatKey = AuthoringValues.OptionalText(dto.RequiredStatKey),
            RequiredStatValue = dto.RequiredStatValue ?? 0,
            SortOrder = dto.SortOrder ?? 0,
        };
    }

    private static ItemCategoryDefinition? MapItemCategory(
        ItemCategoryDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("An item category entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var icon = AuthoringValues.OptionalGuid(diagnostics, dto.Icon, source, "icon");
        return new ItemCategoryDefinition
        {
            Id = new ContentId<ItemCategoryDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = AuthoringValues.Text(diagnostics, dto.Key, source, "key"),
            Icon = icon is { } iconValue ? new AssetId(iconValue) : null,
            Parent = OptionalId<ItemCategoryDefinition>(diagnostics, dto.Parent, source, "parent"),
            SortOrder = dto.SortOrder ?? 0,
            ShowAsFilter = dto.ShowAsFilter ?? true,
        };
    }

    private static DamageTypeDefinition? MapDamageType(
        DamageTypeDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A damage type entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var icon = AuthoringValues.OptionalGuid(diagnostics, dto.Icon, source, "icon");
        var hitSound = AuthoringValues.OptionalGuid(diagnostics, dto.HitSound, source, "hitSound");
        var hitEffect = AuthoringValues.OptionalGuid(diagnostics, dto.HitEffect, source, "hitEffect");
        return new DamageTypeDefinition
        {
            Id = new ContentId<DamageTypeDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = AuthoringValues.Text(diagnostics, dto.Key, source, "key"),
            Icon = icon is { } iconValue ? new AssetId(iconValue) : null,
            Category = string.IsNullOrWhiteSpace(dto.Category)
                ? DamageCategory.Physical
                : AuthoringValues.Enum<DamageCategory>(diagnostics, dto.Category, source, "category"),
            Color = MapColor(diagnostics, dto.Color, source),
            HitSound = hitSound is { } sound ? new AssetId(sound) : null,
            HitEffect = hitEffect is { } effect ? new AssetId(effect) : null,
        };
    }

    private static RarityDefinition? MapRarity(RarityDto? dto, string source, CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A rarity entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var dropSound = AuthoringValues.OptionalGuid(diagnostics, dto.DropSound, source, "dropSound");
        return new RarityDefinition
        {
            Id = new ContentId<RarityDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = AuthoringValues.Text(diagnostics, dto.Key, source, "key"),
            Color = MapColor(diagnostics, dto.Color, source),
            SortOrder = dto.SortOrder ?? 0,
            DropSound = dropSound is { } sound ? new AssetId(sound) : null,
            GroundLight = dto.GroundLight ?? 0,
        };
    }

    private static WeatherDefinition? MapWeather(WeatherDto? dto, string source, CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A weather entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        AssetId? Asset(string? text, string field) =>
            AuthoringValues.OptionalGuid(diagnostics, text, source, field) is { } value ? new AssetId(value) : null;

        return new WeatherDefinition
        {
            Id = new ContentId<WeatherDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Picture = Asset(dto.Picture, "picture"),
            Color = MapColor(diagnostics, dto.Color, source),
            Particles = dto.Particles ?? 0,
            Width = dto.Width ?? 1,
            Length = dto.Length ?? 1,
            FallSpeed = dto.FallSpeed ?? 0,
            Wind = dto.Wind ?? 0,
            Sway = dto.Sway ?? 0,
            Splashes = dto.Splashes ?? false,
            Darkness = dto.Darkness ?? 0,
            FogPicture = Asset(dto.FogPicture, "fogPicture"),
            FogOpacity = dto.FogOpacity ?? 0,
            LightningPerMinute = dto.LightningPerMinute ?? 0,
            Sound = Asset(dto.Sound, "sound"),
            Thunder = Asset(dto.Thunder, "thunder"),
        };
    }

    private static VisualEffectDefinition? MapVisualEffect(
        VisualEffectDto? dto, string source, CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A visual effect entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        AssetId? Asset(string? text, string field) =>
            AuthoringValues.OptionalGuid(diagnostics, text, source, field) is { } value ? new AssetId(value) : null;

        var groups = new List<VisualEffectParticles>(dto.Particles?.Count ?? 0);
        for (var i = 0; i < (dto.Particles?.Count ?? 0); i++)
        {
            var row = dto.Particles![i];
            var rowSource = CompileSources.Entry(source, FormattableString.Invariant($"particles[{i}]"));
            var defaults = new VisualEffectParticles();
            groups.Add(new VisualEffectParticles
            {
                Picture = Asset(row?.Picture, "picture"),
                Anchor = row?.Anchor is null
                    ? defaults.Anchor
                    : AuthoringValues.Enum<VisualEffectAnchor>(diagnostics, row.Anchor, rowSource, "anchor"),
                OffsetX = row?.OffsetX ?? defaults.OffsetX,
                OffsetY = row?.OffsetY ?? defaults.OffsetY,
                StartMs = row?.StartMs ?? defaults.StartMs,
                EmitMs = row?.EmitMs ?? defaults.EmitMs,
                Count = row?.Count ?? defaults.Count,
                LifeMs = row?.LifeMs ?? defaults.LifeMs,
                AreaRadius = row?.AreaRadius ?? defaults.AreaRadius,
                Direction = row?.Direction ?? defaults.Direction,
                Spread = row?.Spread ?? defaults.Spread,
                Speed = row?.Speed ?? defaults.Speed,
                Gravity = row?.Gravity ?? defaults.Gravity,
                SizeStart = row?.SizeStart ?? defaults.SizeStart,
                SizeEnd = row?.SizeEnd ?? defaults.SizeEnd,
                ColorStart = row?.ColorStart is { } start ? MapColor(diagnostics, start, rowSource) : defaults.ColorStart,
                ColorEnd = row?.ColorEnd is { } end ? MapColor(diagnostics, end, rowSource) : defaults.ColorEnd,
                Follows = row?.Follows ?? false,
                Turns = row?.Turns ?? false,
                Additive = row?.Additive ?? false,
                Depth = row?.Depth is null
                    ? defaults.Depth
                    : AuthoringValues.Enum<VisualEffectDepth>(diagnostics, row.Depth, rowSource, "depth"),
                GlowsInDark = row?.GlowsInDark ?? false,
            });
        }

        var pictures = new List<VisualEffectPicture>(dto.Pictures?.Count ?? 0);
        for (var i = 0; i < (dto.Pictures?.Count ?? 0); i++)
        {
            var row = dto.Pictures![i];
            var rowSource = CompileSources.Entry(source, FormattableString.Invariant($"pictures[{i}]"));
            var defaults = new VisualEffectPicture();
            pictures.Add(new VisualEffectPicture
            {
                Picture = new AssetId(AuthoringValues.RequiredGuid(diagnostics, row?.Picture, rowSource, "picture")),
                Columns = row?.Columns ?? defaults.Columns,
                Rows = row?.Rows ?? defaults.Rows,
                FrameMs = row?.FrameMs ?? defaults.FrameMs,
                StartMs = row?.StartMs ?? defaults.StartMs,
                DurationMs = row?.DurationMs ?? defaults.DurationMs,
                Anchor = row?.Anchor is null
                    ? defaults.Anchor
                    : AuthoringValues.Enum<VisualEffectAnchor>(diagnostics, row.Anchor, rowSource, "anchor"),
                OffsetX = row?.OffsetX ?? defaults.OffsetX,
                OffsetY = row?.OffsetY ?? defaults.OffsetY,
                ScalePercent = row?.ScalePercent ?? defaults.ScalePercent,
                Tint = row?.Tint is { } tint ? MapColor(diagnostics, tint, rowSource) : defaults.Tint,
                Additive = row?.Additive ?? false,
                Depth = row?.Depth is null
                    ? defaults.Depth
                    : AuthoringValues.Enum<VisualEffectDepth>(diagnostics, row.Depth, rowSource, "depth"),
                GlowsInDark = row?.GlowsInDark ?? false,
                Follows = row?.Follows ?? defaults.Follows,
                Turns = row?.Turns ?? false,
            });
        }

        var effectDefaults = new VisualEffectDefinition { Id = default, Name = default };
        return new VisualEffectDefinition
        {
            Id = new ContentId<VisualEffectDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Particles = [.. groups],
            Pictures = [.. pictures],
            LightRadius = dto.LightRadius ?? 0,
            LightColor = dto.LightColor is { } lightColor ? MapColor(diagnostics, lightColor, source) : effectDefaults.LightColor,
            LightStartMs = dto.LightStartMs ?? 0,
            LightMs = dto.LightMs ?? effectDefaults.LightMs,
            LightFlickers = dto.LightFlickers ?? false,
            ShakePixels = dto.ShakePixels ?? 0,
            ShakeMs = dto.ShakeMs ?? effectDefaults.ShakeMs,
            FlashOpacity = dto.FlashOpacity ?? 0,
            FlashColor = dto.FlashColor is { } flashColor ? MapColor(diagnostics, flashColor, source) : effectDefaults.FlashColor,
            FlashMs = dto.FlashMs ?? effectDefaults.FlashMs,
            Sound = Asset(dto.Sound, "sound"),
            SoundDelayMs = dto.SoundDelayMs ?? 0,
            Moment = dto.Moment is null
                ? VisualEffectMoment.None
                : AuthoringValues.Enum<VisualEffectMoment>(diagnostics, dto.Moment, source, "moment"),
            HitStopMs = dto.HitStopMs ?? 0,
            PushPixels = dto.PushPixels ?? 0,
            VictimFlashMs = dto.VictimFlashMs ?? 0,
            Priority = dto.Priority is null
                ? effectDefaults.Priority
                : AuthoringValues.Enum<VisualEffectPriority>(diagnostics, dto.Priority, source, "priority"),
        };
    }

    private static VariableDefinition? MapVariable(VariableDto? dto, string source, CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A variable entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var key = AuthoringValues.Text(diagnostics, dto.Key, source, "key");
        if (!VariableDefinition.IsValidKey(key))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"Variable key '{key}' must be lowercase letters, digits, underscores, or dots."),
                CompileSources.Entry(source, "key"),
                "Use a key like 'chest_opened' or 'town.logs'.");
            return null;
        }

        return new VariableDefinition
        {
            Id = new ContentId<VariableDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = key,
            Folder = AuthoringValues.OptionalText(dto.Folder),
            Kind = string.IsNullOrWhiteSpace(dto.Kind)
                ? VariableType.Switch
                : AuthoringValues.Enum<VariableType>(diagnostics, dto.Kind, source, "kind"),
            Scope = string.IsNullOrWhiteSpace(dto.Scope)
                ? VariableScope.Character
                : AuthoringValues.Enum<VariableScope>(diagnostics, dto.Scope, source, "scope"),
            Lifetime = string.IsNullOrWhiteSpace(dto.Lifetime)
                ? VariableLifetime.Forever
                : AuthoringValues.Enum<VariableLifetime>(diagnostics, dto.Lifetime, source, "lifetime"),
            DefaultSwitch = dto.DefaultSwitch ?? false,
            DefaultNumber = dto.DefaultNumber ?? 0L,
            DefaultText = dto.DefaultText ?? string.Empty,
            MinValue = dto.MinValue,
            MaxValue = dto.MaxValue,
            ClientVisible = dto.ClientVisible ?? false,
            TrackLeaderboard = dto.TrackLeaderboard ?? false,
        };
    }

    private static EventDefinition? MapEvent(
        EventDto? dto,
        string source,
        CompileDiagnosticBag diagnostics,
        EffectRegistry registry)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("An event entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var pages = ImmutableArray.CreateBuilder<EventPage>();
        foreach (var page in dto.Pages ?? [])
        {
            var at = CompileSources.Entry(source, FormattableString.Invariant($"pages[{pages.Count}]"));
            var picture = AuthoringValues.OptionalGuid(diagnostics, page?.Picture, at, "picture");
            pages.Add(new EventPage
            {
                Conditions = MapConditions(diagnostics, page?.Conditions, at, "conditions"),
                Trigger = string.IsNullOrWhiteSpace(page?.Trigger)
                    ? EventTrigger.Talk
                    : AuthoringValues.Enum<EventTrigger>(diagnostics, page.Trigger, at, "trigger"),
                About = page?.About?.Trim() ?? string.Empty,
                Help = string.IsNullOrWhiteSpace(page?.Help) ? default : new LocalizationKey(page.Help),
                Values = [.. (page?.Values ?? []).Select(static value => value?.Trim() ?? string.Empty)],
                CooldownSeconds = page?.CooldownSeconds ?? 0,
                Picture = picture is { } asset ? new AssetId(asset) : AssetId.Empty,
                Blocks = page?.Blocks ?? false,
                HoldsPlayer = page?.HoldsPlayer ?? false,
                Layer = string.IsNullOrWhiteSpace(page?.Layer)
                    ? EventLayer.Same
                    : AuthoringValues.Enum<EventLayer>(diagnostics, page.Layer, at, "layer"),
                Commands = MapCommands(diagnostics, page?.Commands, at, "commands", registry, 0),
            });
        }

        return new EventDefinition
        {
            Id = new ContentId<EventDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            OneAtATime = dto.OneAtATime ?? false,
            Pages = pages.ToImmutable(),
        };
    }

    private static ImmutableArray<EventCommand> MapCommands(
        CompileDiagnosticBag diagnostics,
        List<EventCommandDto>? dtos,
        string source,
        string field,
        EffectRegistry registry,
        int depth)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var commands = ImmutableArray.CreateBuilder<EventCommand>(dtos.Count);
        for (var i = 0; i < dtos.Count; i++)
        {
            var at = CompileSources.Entry(source, FormattableString.Invariant($"{field}[{i}]"));
            var dto = dtos[i];
            if (depth > EventDefinition.MaxDepth)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"Commands nest more than {EventDefinition.MaxDepth} deep."),
                    at,
                    "Flatten the branches.");
                return [];
            }

            LocalizationKey Line() => new(AuthoringValues.Text(diagnostics, dto?.Text, at, "text"));

            ContentId<NpcDefinition> Npc() =>
                new(AuthoringValues.OptionalGuid(diagnostics, dto?.Npc, at, "npc") ?? Guid.Empty);

            switch (dto?.Do?.Trim().ToLowerInvariant())
            {
                case "effects":
                    commands.Add(new EffectsCommand(MapEffects(diagnostics, dto.Effects, at, registry)));
                    break;
                case "say":
                    commands.Add(new SayCommand(Line()));
                    break;
                case "choices":
                    var choices = ImmutableArray.CreateBuilder<EventChoice>();
                    foreach (var choice in dto.Choices ?? [])
                    {
                        var chosen = CompileSources.Entry(at, FormattableString.Invariant($"choices[{choices.Count}]"));
                        choices.Add(new EventChoice(
                            new LocalizationKey(AuthoringValues.Text(diagnostics, choice?.Text, chosen, "text")),
                            MapConditions(diagnostics, choice?.Conditions, chosen, "conditions"),
                            MapCommands(diagnostics, choice?.Commands, chosen, "commands", registry, depth + 1)));
                    }

                    commands.Add(new ChoicesCommand(Line(), choices.ToImmutable()));
                    break;
                case "if":
                    commands.Add(new IfCommand(
                        MapConditions(diagnostics, dto.Conditions, at, "conditions"),
                        MapCommands(diagnostics, dto.Then, at, "then", registry, depth + 1),
                        MapCommands(diagnostics, dto.Else, at, "else", registry, depth + 1)));
                    break;
                case "wait":
                    commands.Add(new WaitCommand(dto.Ticks ?? 0));
                    break;
                case "end":
                    commands.Add(new EndCommand());
                    break;
                case "repeat":
                    commands.Add(new RepeatCommand(
                        MapCommands(diagnostics, dto.Commands, at, "commands", registry, depth + 1)));
                    break;
                case "call":
                    commands.Add(new CallCommand(new ContentId<EventDefinition>(
                        AuthoringValues.RequiredGuid(diagnostics, dto.Event, at, "event"))));
                    break;
                case "break":
                    commands.Add(new BreakCommand());
                    break;
                case "notice":
                    commands.Add(new NoticeCommand(Line()));
                    break;
                case "music":
                    commands.Add(new MusicCommand(new AssetId(
                        AuthoringValues.OptionalGuid(diagnostics, dto.Sound, at, "sound") ?? Guid.Empty)));
                    break;
                case "spawn":
                    commands.Add(new SpawnNpcCommand(Npc(), dto.Count ?? 1));
                    break;
                case "despawn":
                    commands.Add(new RemoveNpcCommand(Npc()));
                    break;
                case "hide" or "show":
                    commands.Add(new HideNpcCommand(Npc(), dto.Do == "hide"));
                    break;
                case "visual":
                    commands.Add(new VisualCommand(
                        new ContentId<VisualEffectDefinition>(
                            AuthoringValues.RequiredGuid(diagnostics, dto.Visual, at, "visual")),
                        dto.AtEvent ?? false,
                        Npc()));
                    break;
                case "shop":
                    commands.Add(new ShopCommand(new ContentId<ShopDefinition>(
                        AuthoringValues.RequiredGuid(diagnostics, dto.Shop, at, "shop"))));
                    break;
                case "walk":
                    commands.Add(new WalkCommand(
                        Npc(), AuthoringValues.Enum<Direction>(diagnostics, dto.Direction, at, "direction"), dto.Tiles ?? 0));
                    break;
                case "face":
                    commands.Add(new FaceCommand(Npc(), string.IsNullOrWhiteSpace(dto.Direction)
                        ? Direction.None
                        : AuthoringValues.Enum<Direction>(diagnostics, dto.Direction, at, "direction")));
                    break;
                case "look":
                    commands.Add(new LookCommand(new ContentId<LookDefinition>(
                        AuthoringValues.RequiredGuid(diagnostics, dto.Look, at, "look"))));
                    break;
                case "title":
                    commands.Add(new TitleCommand(new LocalizationKey(dto.Text?.Trim() ?? string.Empty)));
                    break;
                case "namecolor":
                    LookTint? color = null;
                    if (!string.IsNullOrWhiteSpace(dto.Color))
                    {
                        if (NameColors.TryParse(dto.Color, out var parsed))
                        {
                            color = parsed;
                        }
                        else
                        {
                            diagnostics.Error(
                                CompileDiagnosticCodes.InvalidValue,
                                FormattableString.Invariant($"'{dto.Color}' is not a colour."),
                                at,
                                "Write it as #RRGGBB, or leave it out for the usual colour.");
                        }
                    }

                    commands.Add(new NameColorCommand(color));
                    break;
                case "givequest" or "finishquest":
                    commands.Add(new QuestCommand(
                        new ContentId<QuestDefinition>(
                            AuthoringValues.RequiredGuid(diagnostics, dto.Quest, at, "quest")),
                        dto.Do!.Trim().StartsWith("finish", StringComparison.OrdinalIgnoreCase)));
                    break;
                case "sound":
                    commands.Add(new SoundCommand(
                        new AssetId(AuthoringValues.RequiredGuid(diagnostics, dto.Sound, at, "sound"))));
                    break;
                default:
                    diagnostics.Error(
                        CompileDiagnosticCodes.InvalidValue,
                        FormattableString.Invariant($"The event command '{dto?.Do}' is not known."),
                        at,
                        "Use effects, say, choices, if, repeat, break, call, notice, sound, music, visual, shop, walk, face, spawn, despawn, hide, show, look, title, nameColor, giveQuest, finishQuest, wait or end.");
                    break;
            }
        }

        return commands.ToImmutable();
    }

    private static SpellDefinition? MapSpell(
        SpellDto? dto,
        string source,
        CompileDiagnosticBag diagnostics,
        EffectRegistry registry)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A spell entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var key = AuthoringValues.Text(diagnostics, dto.Key, source, "key");
        if (!SpellDefinition.IsValidKey(key))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"Spell key '{key}' must be lowercase letters, digits, underscores, or dots."),
                CompileSources.Entry(source, "key"),
                "Use a key like 'fireball' or 'heal'.");
            return null;
        }

        var classes = ImmutableArray.CreateBuilder<ContentId<ClassDefinition>>();
        foreach (var entry in dto.Classes ?? [])
        {
            if (OptionalId<ClassDefinition>(diagnostics, entry, source, "classes") is { } classId)
            {
                classes.Add(classId);
            }
        }

        AssetId Asset(string? text, string field) =>
            AuthoringValues.OptionalGuid(diagnostics, text, source, field) is { } guid ? new AssetId(guid) : AssetId.Empty;

        return new SpellDefinition
        {
            Id = new ContentId<SpellDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = key,
            Icon = Asset(dto.Icon, "icon"),
            School = dto.School ?? string.Empty,
            Target = string.IsNullOrWhiteSpace(dto.Target)
                ? SpellTarget.Enemy
                : AuthoringValues.Enum<SpellTarget>(diagnostics, dto.Target, source, "target"),
            RangeTiles = dto.RangeTiles ?? 1,
            RadiusTiles = dto.RadiusTiles ?? 0,
            MaxTargets = dto.MaxTargets ?? 0,
            ManaCost = dto.ManaCost ?? 0,
            HealthCost = dto.HealthCost ?? 0,
            CostItem = OptionalId<ItemDefinition>(diagnostics, dto.CostItem, source, "costItem"),
            CostItemCount = dto.CostItemCount ?? 0,
            CastTicks = dto.CastTicks ?? 0,
            CooldownTicks = dto.CooldownTicks ?? 0,
            CooldownGroup = dto.CooldownGroup ?? string.Empty,
            MoveWhileCasting = dto.MoveWhileCasting ?? false,
            InterruptedByDamage = dto.InterruptedByDamage ?? false,
            LearnAtLevel = dto.LearnAtLevel ?? 0,
            Classes = classes.ToImmutable(),
            Effects = MapEffects(diagnostics, dto.Effects, source, registry),
            CasterEffects = MapEffects(diagnostics, dto.CasterEffects, source, registry),
            Conditions = MapConditions(diagnostics, dto.Conditions, source, "conditions"),
            ProjectileSpeed = dto.ProjectileSpeed ?? 0,
            ProjectilePierce = dto.ProjectilePierce ?? 0,
            ProjectileHoming = dto.ProjectileHoming ?? false,
            ProjectileSprite = Asset(dto.ProjectileSprite, "projectileSprite"),
            CastSound = Asset(dto.CastSound, "castSound"),
            CastingVisual = OptionalId<VisualEffectDefinition>(diagnostics, dto.CastingVisual, source, "castingVisual"),
            CastVisual = OptionalId<VisualEffectDefinition>(diagnostics, dto.CastVisual, source, "castVisual"),
            ProjectileVisual = OptionalId<VisualEffectDefinition>(diagnostics, dto.ProjectileVisual, source, "projectileVisual"),
            ImpactVisual = OptionalId<VisualEffectDefinition>(diagnostics, dto.ImpactVisual, source, "impactVisual"),
        };
    }

    private static StatusDefinition? MapStatus(
        StatusDto? dto,
        string source,
        CompileDiagnosticBag diagnostics,
        EffectRegistry registry)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A status entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var key = AuthoringValues.Text(diagnostics, dto.Key, source, "key");
        if (!StatusDefinition.IsValidKey(key))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"Status key '{key}' must be lowercase letters, digits, underscores, or dots."),
                CompileSources.Entry(source, "key"),
                "Use a key like 'poison', 'haste', or 'stun'.");
            return null;
        }

        var icon = AuthoringValues.OptionalGuid(diagnostics, dto.Icon, source, "icon");
        var endTriggers = StatusEndTrigger.None;
        if (dto.EndTriggers is not null)
        {
            foreach (var trigger in dto.EndTriggers)
            {
                if (!string.IsNullOrWhiteSpace(trigger))
                {
                    endTriggers |= AuthoringValues.Enum<StatusEndTrigger>(diagnostics, trigger, source, "endTriggers");
                }
            }
        }
        else
        {
            endTriggers = StatusEndTrigger.Death;
        }

        var restrictions = StatusRestriction.None;
        if (dto.Restrictions is not null)
        {
            foreach (var restriction in dto.Restrictions)
            {
                if (!string.IsNullOrWhiteSpace(restriction))
                {
                    restrictions |= AuthoringValues.Enum<StatusRestriction>(diagnostics, restriction, source, "restrictions");
                }
            }
        }

        return new StatusDefinition
        {
            Id = new ContentId<StatusDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Key = key,
            Icon = icon is { } iconId ? new AssetId(iconId) : AssetId.Empty,
            Polarity = string.IsNullOrWhiteSpace(dto.Polarity)
                ? StatusPolarity.Negative
                : AuthoringValues.Enum<StatusPolarity>(diagnostics, dto.Polarity, source, "polarity"),
            Category = string.IsNullOrWhiteSpace(dto.Category)
                ? StatusCategory.None
                : AuthoringValues.Enum<StatusCategory>(diagnostics, dto.Category, source, "category"),
            Preset = string.IsNullOrWhiteSpace(dto.Preset)
                ? StatusPreset.Custom
                : AuthoringValues.Enum<StatusPreset>(diagnostics, dto.Preset, source, "preset"),
            Tint = dto.Tint is not null ? MapColor(diagnostics, dto.Tint, source) : null,
            DurationTicks = dto.DurationTicks ?? 100,
            CountsOffline = dto.CountsOffline ?? false,
            EndTriggers = endTriggers,
            Stacking = string.IsNullOrWhiteSpace(dto.Stacking)
                ? StatusStackRule.Refresh
                : AuthoringValues.Enum<StatusStackRule>(diagnostics, dto.Stacking, source, "stacking"),
            MaxStacks = dto.MaxStacks ?? 1,
            MaxDurationTicks = dto.MaxDurationTicks ?? 0,
            Restrictions = restrictions,
            MoveSpeedPercent = dto.MoveSpeedPercent ?? 0,
            ShieldAmount = dto.ShieldAmount ?? 0,
            PeriodicIntervalTicks = dto.PeriodicIntervalTicks ?? 0,
            PeriodicDamage = dto.PeriodicDamage ?? 0,
            PeriodicDamageType = OptionalId<DamageTypeDefinition>(
                diagnostics, dto.PeriodicDamageType, source, "periodicDamageType"),
            PeriodicHeal = dto.PeriodicHeal ?? 0,
            LightRadiusTiles = dto.LightRadiusTiles ?? 0,
            ResistStatKey = dto.ResistStatKey ?? string.Empty,
            ResistPerPointPerMille = dto.ResistPerPointPerMille ?? 0,
            DiminishingReturns = dto.DiminishingReturns ?? false,
            Modifiers = MapModifiers(diagnostics, dto.Modifiers, source),
            StatModifiers = MapStatModifiers(diagnostics, dto.StatModifiers, source),
            OnStartEffects = MapEffects(diagnostics, dto.OnStartEffects, source, registry),
            OnEndEffects = MapEffects(diagnostics, dto.OnEndEffects, source, registry),
            OnMaxStackEffects = MapEffects(diagnostics, dto.OnMaxStackEffects, source, registry),
            OnHitEffects = MapEffects(diagnostics, dto.OnHitEffects, source, registry),
            WhenHitEffects = MapEffects(diagnostics, dto.WhenHitEffects, source, registry),
            Visual = OptionalId<VisualEffectDefinition>(diagnostics, dto.Visual, source, "visual"),
        };
    }

    internal static LookTint MapColor(CompileDiagnosticBag diagnostics, ColorDto? dto, string source) =>
        dto is null
            ? LookTint.White
            : new LookTint(
                MapColorChannel(diagnostics, dto.R, source, "color.r"),
                MapColorChannel(diagnostics, dto.G, source, "color.g"),
                MapColorChannel(diagnostics, dto.B, source, "color.b"),
                dto.A is null ? (byte)255 : MapColorChannel(diagnostics, dto.A, source, "color.a"));

    private static ImmutableArray<DamageResistance> MapResistances(
        CompileDiagnosticBag diagnostics,
        List<ResistanceDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var resistances = ImmutableArray.CreateBuilder<DamageResistance>(dtos.Count);
        for (var index = 0; index < dtos.Count; index++)
        {
            var entrySource = CompileSources.Entry(source, FormattableString.Invariant($"resistances[{index}]"));
            resistances.Add(new DamageResistance(
                new ContentId<DamageTypeDefinition>(
                    AuthoringValues.RequiredGuid(diagnostics, dtos[index]?.Type, entrySource, "type")),
                AuthoringValues.Int(diagnostics, dtos[index]?.PerMille, entrySource, "perMille")));
        }

        return resistances.MoveToImmutable();
    }

    private static ImmutableArray<StatModifier> MapStatModifiers(
        CompileDiagnosticBag diagnostics,
        List<StatModifierDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var modifiers = ImmutableArray.CreateBuilder<StatModifier>(dtos.Count);
        for (var index = 0; index < dtos.Count; index++)
        {
            var entrySource = CompileSources.Entry(source, FormattableString.Invariant($"statModifiers[{index}]"));
            modifiers.Add(new StatModifier(
                AuthoringValues.Text(diagnostics, dtos[index]?.Stat, entrySource, "stat"),
                AuthoringValues.Int(diagnostics, dtos[index]?.Amount, entrySource, "amount"),
                dtos[index]?.Percent ?? false,
                dtos[index]?.PerLevel ?? false));
        }

        return modifiers.MoveToImmutable();
    }

    private static System.Collections.Immutable.ImmutableArray<LookDefinition> MapLooks(
        CompileDiagnosticBag diagnostics,
        List<LookDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var looks = new List<LookDefinition>(dtos.Count);
        for (var i = 0; i < dtos.Count; i++)
        {
            var lookSource = CompileSources.Entry(source, FormattableString.Invariant($"looks[{i}]"));
            var dto = dtos[i];
            var id = AuthoringValues.RequiredGuid(diagnostics, dto?.Id, lookSource, "id");
            if (id == Guid.Empty)
            {
                continue;
            }

            looks.Add(new LookDefinition
            {
                Id = new ContentId<LookDefinition>(id),
                Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto?.Name, lookSource, "name")),
                Description = ToKey(AuthoringValues.OptionalText(dto?.Description)),
                Layers = MapLookLayers(diagnostics, dto?.Layers, lookSource, "layers"),
            });
        }

        return [.. looks];
    }

    private static System.Collections.Immutable.ImmutableArray<LookLayer> MapLookLayers(
        CompileDiagnosticBag diagnostics,
        List<LookLayerDto>? dtos,
        string source,
        string field)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var layers = new List<LookLayer>(dtos.Count);
        for (var i = 0; i < dtos.Count; i++)
        {
            var layerSource = CompileSources.Entry(source, FormattableString.Invariant($"{field}[{i}]"));
            var dto = dtos[i];
            var directionOrder = System.Collections.Immutable.ImmutableArray<int>.Empty;
            if (dto?.DirectionOrder is { } orders)
            {
                if (orders.Count != 4)
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.InvalidValue,
                        FormattableString.Invariant(
                            $"The field 'directionOrder' must list four orders (up, right, down, left), but it lists {orders.Count}."),
                        layerSource,
                        "Write one order for each cardinal direction, or omit the field.");
                }
                else
                {
                    directionOrder = [.. orders];
                }
            }

            layers.Add(new LookLayer
            {
                Role = AuthoringValues.Enum<LookLayerRole>(diagnostics, dto?.Role, layerSource, "role"),
                Sheet = new AssetId(AuthoringValues.RequiredGuid(diagnostics, dto?.Sheet, layerSource, "sheet")),
                Tint = MapTint(diagnostics, dto?.Tint, layerSource),
                Order = dto?.Order ?? 0,
                DirectionOrder = directionOrder,
                HeldAt = dto?.HeldAt is { Length: > 0 } heldAt
                    ? AuthoringValues.Enum<AnchorPoint>(diagnostics, heldAt, layerSource, "heldAt")
                    : AnchorPoint.None,
            });
        }

        return [.. layers];
    }

    private static LookTint? MapTint(
        CompileDiagnosticBag diagnostics,
        LookTintDto? dto,
        string source)
    {
        if (dto is null)
        {
            return null;
        }

        return new LookTint(
            MapColorChannel(diagnostics, dto.R, source, "tint.r"),
            MapColorChannel(diagnostics, dto.G, source, "tint.g"),
            MapColorChannel(diagnostics, dto.B, source, "tint.b"),
            dto.A is null ? (byte)255 : MapColorChannel(diagnostics, dto.A, source, "tint.a"));
    }

    private static byte MapColorChannel(
        CompileDiagnosticBag diagnostics,
        int? value,
        string source,
        string field)
    {
        var channel = AuthoringValues.Int(diagnostics, value, source, field);
        if (channel is < 0 or > 255)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The colour channel '{field}' must be between 0 and 255, but it is {channel}."),
                source,
                "Use a value from 0 through 255.");
            return 0;
        }

        return (byte)channel;
    }

    private static WeaponProfile? MapWeapon(CompileDiagnosticBag diagnostics, WeaponDto? dto, string source)
    {
        if (dto is null)
        {
            return null;
        }

        AssetId Asset(string? text, string field) =>
            AuthoringValues.OptionalGuid(diagnostics, text, source, field) is { } value ? new AssetId(value) : AssetId.Empty;

        return new WeaponProfile
        {
            Shape = AuthoringValues.OptionalEnum<WeaponShape>(diagnostics, dto.Shape, source, "weapon.shape") ?? WeaponShape.Arc,
            RangeTiles = dto.RangeTiles ?? 1,
            AttackTicks = dto.AttackTicks ?? 0,
            MaxTargets = dto.MaxTargets ?? 0,
            DamagePercent = dto.DamagePercent ?? 100,
            ProjectileSpeed = dto.ProjectileSpeed ?? 0,
            ProjectileSprite = Asset(dto.ProjectileSprite, "weapon.projectileSprite"),
            SwingSound = Asset(dto.SwingSound, "weapon.swingSound"),
            SwingVisual = OptionalId<VisualEffectDefinition>(diagnostics, dto.SwingVisual, source, "weapon.swingVisual"),
            ProjectileVisual = OptionalId<VisualEffectDefinition>(diagnostics, dto.ProjectileVisual, source, "weapon.projectileVisual"),
            ImpactVisual = OptionalId<VisualEffectDefinition>(diagnostics, dto.ImpactVisual, source, "weapon.impactVisual"),
        };
    }

    private static ItemAppearance? MapItemAppearance(
        CompileDiagnosticBag diagnostics,
        ItemAppearanceDto? dto,
        string source)
    {
        if (dto is null)
        {
            return null;
        }

        var appearanceSource = CompileSources.Entry(source, "appearance");
        var hideRoles = new List<LookLayerRole>();
        for (var i = 0; i < (dto.HideRoles?.Count ?? 0); i++)
        {
            var roleSource = CompileSources.Entry(
                appearanceSource,
                FormattableString.Invariant($"hideRoles[{i}]"));
            hideRoles.Add(AuthoringValues.Enum<LookLayerRole>(
                diagnostics,
                dto.HideRoles![i],
                roleSource,
                "role"));
        }

        return new ItemAppearance
        {
            AddLayers = MapLookLayers(diagnostics, dto.AddLayers, appearanceSource, "addLayers"),
            HideRoles = [.. hideRoles],
        };
    }

    private static ItemDefinition? MapItem(
        ItemDto? dto,
        string source,
        CompileDiagnosticBag diagnostics,
        EffectRegistry effects)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("An item entry is null.");
        }

        if (dto.PotionEffects is { } legacy && legacy.ValueKind != JsonValueKind.Undefined)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.LegacyPotionEffects,
                "The field 'potionEffects' was removed and is ignored; item effects use the shared 'effects' list.",
                source,
                "Move each potion effect into 'effects' as a shared effect object with a 'type' field.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var requiredClass = AuthoringValues.OptionalGuid(diagnostics, dto.RequiredClass, source, "requiredClass");

        return new ItemDefinition
        {
            Id = new ContentId<ItemDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Icon = new AssetId(AuthoringValues.RequiredGuid(diagnostics, dto.Icon, source, "icon")),
            Kind = AuthoringValues.Enum<ItemKind>(diagnostics, dto.Kind, source, "kind"),
            Stackable = AuthoringValues.Bool(diagnostics, dto.Stackable, source, "stackable"),
            MaxStack = AuthoringValues.Int(diagnostics, dto.MaxStack, source, "maxStack"),
            EquipSlot = AuthoringValues.OptionalEnum<EquipmentSlot>(
                diagnostics,
                dto.EquipSlot,
                source,
                "equipSlot"),
            EquipSlotId = OptionalId<EquipmentSlotDefinition>(diagnostics, dto.EquipSlotId, source, "equipSlotId"),
            Category = OptionalId<ItemCategoryDefinition>(diagnostics, dto.Category, source, "category"),
            Rarity = OptionalId<RarityDefinition>(diagnostics, dto.Rarity, source, "rarity"),
            DamageType = OptionalId<DamageTypeDefinition>(diagnostics, dto.DamageType, source, "damageType"),
            StatModifiers = MapStatModifiers(diagnostics, dto.StatModifiers, source),
            Resistances = MapResistances(diagnostics, dto.Resistances, source),
            RequiredClass = requiredClass is { } classValue
                ? new ContentId<ClassDefinition>(classValue)
                : null,
            Price = AuthoringValues.Int(diagnostics, dto.Price, source, "price"),
            PotionExperience = dto.PotionExperience ?? 0,
            Modifiers = MapModifiers(diagnostics, dto.Modifiers, source),
            Effects = MapEffects(diagnostics, dto.Effects, source, effects),
            UseConditions = MapConditions(diagnostics, dto.UseConditions, source, "useConditions"),
            Appearance = MapItemAppearance(diagnostics, dto.Appearance, source),
            Weapon = MapWeapon(diagnostics, dto.Weapon, source),
        };
    }

    private static NpcDefinition? MapNpc(
        NpcDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("An NPC entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var shop = AuthoringValues.OptionalGuid(diagnostics, dto.Shop, source, "shop");
        var conversation = OptionalId<DialogueDefinition>(diagnostics, dto.Conversation, source, "conversation");

        return new NpcDefinition
        {
            Id = new ContentId<NpcDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Sprite = new AssetId(AuthoringValues.RequiredGuid(diagnostics, dto.Sprite, source, "sprite")),
            Behavior = AuthoringValues.Enum<NpcBehavior>(diagnostics, dto.Behavior, source, "behavior"),
            Appears = dto.Appears is null
                ? NpcPresence.Always
                : AuthoringValues.Enum<NpcPresence>(diagnostics, dto.Appears, source, "appears"),
            Stats = new StatBlock(
                AuthoringValues.Int(diagnostics, dto.Stats?.Strength, source, "stats.strength"),
                AuthoringValues.Int(diagnostics, dto.Stats?.Endurance, source, "stats.endurance"),
                AuthoringValues.Int(diagnostics, dto.Stats?.Intelligence, source, "stats.intelligence"),
                AuthoringValues.Int(diagnostics, dto.Stats?.Agility, source, "stats.agility"),
                AuthoringValues.Int(diagnostics, dto.Stats?.Will, source, "stats.will")),
            Vitals = MapVitals(diagnostics, dto.Vitals, source, "vitals"),
            AggroRangeTiles = AuthoringValues.Int(diagnostics, dto.AggroRangeTiles, source, "aggroRangeTiles"),
            MovementSpeed = AuthoringValues.Int(diagnostics, dto.MovementSpeed, source, "movementSpeed"),
            ExperienceReward = dto.ExperienceReward ?? 0,
            Drops = MapDrops(diagnostics, dto.Drops, source),
            LootTables = [.. (dto.LootTables ?? []).Select(table => OptionalId<LootTableDefinition>(diagnostics, table, source, "lootTables"))
                .OfType<ContentId<LootTableDefinition>>()],
            Resistances = MapResistances(diagnostics, dto.Resistances, source),
            Dialogue = ToKey(AuthoringValues.OptionalText(dto.Dialogue)),
            Shop = shop is { } shopValue ? new ContentId<ShopDefinition>(shopValue) : null,
            Conversation = conversation,
            Spells = [.. (dto.Spells ?? []).Select(spell => OptionalId<SpellDefinition>(diagnostics, spell, source, "spells"))
                .Where(static spell => spell is not null).Select(static spell => spell!.Value)],
            RespawnSeconds = AuthoringValues.Int(diagnostics, dto.RespawnSeconds, source, "respawnSeconds"),
            Level = dto.Level ?? 1,
            Title = ToKey(AuthoringValues.OptionalText(dto.Title)),
            Tint = MapColor(diagnostics, dto.Tint, source),
            Unattackable = dto.Unattackable ?? false,
            Boss = dto.Boss ?? false,
            LootEveryKill = dto.LootEveryKill ?? false,
            Faction = dto.Faction ?? string.Empty,
            Enemies = [.. dto.Enemies ?? []],
            Weapon = MapWeapon(diagnostics, dto.Weapon, source),
            RareVersion = OptionalId<NpcDefinition>(diagnostics, dto.RareVersion, source, "rareVersion"),
            RareChancePerMille = dto.RareChancePerMille ?? 0,
            LeashTiles = dto.LeashTiles ?? 0,
            Rules = [.. (dto.Rules ?? []).Select(rule => new BehaviorRule
            {
                When = AuthoringValues.Enum<BehaviorWhen>(diagnostics, rule.When, source, "rules.when"),
                Value = rule.Value ?? 0,
                Do = AuthoringValues.Enum<BehaviorDo>(diagnostics, rule.Do, source, "rules.do"),
                Amount = rule.Amount ?? 0,
                Spell = OptionalId<SpellDefinition>(diagnostics, rule.Spell, source, "rules.spell"),
                Npc = OptionalId<NpcDefinition>(diagnostics, rule.Npc, source, "rules.npc"),
                Text = new LocalizationKey(rule.Text),
                CooldownSeconds = rule.CooldownSeconds ?? 0,
            })],
        };
    }

    private static DialogueDefinition? MapDialogue(
        DialogueDto? dto,
        string source,
        CompileDiagnosticBag diagnostics,
        EffectRegistry effects)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A dialogue entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var nodes = new List<DialogueNode>();
        foreach (var (node, i) in (dto.Nodes ?? []).Select(static (node, i) => (node, i)))
        {
            var nodeSource = CompileSources.Entry(source, FormattableString.Invariant($"nodes[{i}]"));
            var choices = new List<DialogueChoice>();
            foreach (var (choice, c) in (node?.Choices ?? []).Select(static (choice, c) => (choice, c)))
            {
                var choiceSource = CompileSources.Entry(nodeSource, FormattableString.Invariant($"choices[{c}]"));
                choices.Add(new DialogueChoice
                {
                    Text = new LocalizationKey(AuthoringValues.Text(diagnostics, choice?.Text, choiceSource, "text")),
                    When = MapCondition(diagnostics, choice?.When, choiceSource),
                    Conditions = MapConditions(diagnostics, choice?.Conditions, choiceSource, "conditions"),
                    Effects = MapEffects(diagnostics, choice?.Effects, choiceSource, effects),
                    Next = AuthoringValues.OptionalText(choice?.Next),
                    OpensShop = choice?.OpensShop ?? false,
                    StartsQuest = OptionalId<QuestDefinition>(diagnostics, choice?.StartsQuest, choiceSource, "startsQuest"),
                    FinishesQuest = OptionalId<QuestDefinition>(diagnostics, choice?.FinishesQuest, choiceSource, "finishesQuest"),
                    LockedText = AuthoringValues.OptionalText(choice?.LockedText) is { } locked
                        ? new LocalizationKey(locked)
                        : LocalizationKey.Empty,
                });
            }

            nodes.Add(new DialogueNode
            {
                Key = AuthoringValues.Text(diagnostics, node?.Key, nodeSource, "key"),
                Text = new LocalizationKey(AuthoringValues.Text(diagnostics, node?.Text, nodeSource, "text")),
                When = MapCondition(diagnostics, node?.When, nodeSource),
                Conditions = MapConditions(diagnostics, node?.Conditions, nodeSource, "conditions"),
                Choices = [.. choices],
            });
        }

        return new DialogueDefinition
        {
            Id = new ContentId<DialogueDefinition>(id),
            Name = LocalizationKey.Empty,
            Nodes = [.. nodes],
        };
    }

    private static ImmutableArray<Condition> MapConditions(
        CompileDiagnosticBag diagnostics,
        List<JsonElement>? entries,
        string source,
        string fieldName)
    {
        if (entries is null || entries.Count == 0)
        {
            return ImmutableArray<Condition>.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<Condition>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entrySource = CompileSources.Entry(source, FormattableString.Invariant($"{fieldName}[{i}]"));
            if (ConditionJson.TryReadOne(entries[i], 0, out var condition, out var error))
            {
                builder.Add(condition!);
            }
            else
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    error ?? "Invalid condition.",
                    entrySource,
                    "Fix the condition object fields.");
            }
        }

        return builder.ToImmutable();
    }

    private static DialogueCondition MapCondition(
        CompileDiagnosticBag diagnostics,
        DialogueConditionDto? dto,
        string source)
    {
        if (dto is null)
        {
            return default;
        }

        var quest = OptionalId<QuestDefinition>(diagnostics, dto.Quest, source, "when.quest");
        return new DialogueCondition(
            quest,
            quest is null ? default : AuthoringValues.Enum<QuestState>(diagnostics, dto.Is, source, "when.is"),
            dto.MinLevel ?? 0);
    }

    private static QuestDefinition? MapQuest(
        QuestDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A quest entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var objectives = new List<QuestObjective>();
        foreach (var (objective, i) in (dto.Objectives ?? []).Select(static (objective, i) => (objective, i)))
        {
            var objectiveSource = CompileSources.Entry(source, FormattableString.Invariant($"objectives[{i}]"));
            objectives.Add(new QuestObjective(
                OptionalId<NpcDefinition>(diagnostics, objective?.Kill, objectiveSource, "kill"),
                OptionalId<ItemDefinition>(diagnostics, objective?.Item, objectiveSource, "item"),
                AuthoringValues.Int(diagnostics, objective?.Count, objectiveSource, "count"),
                OptionalId<NpcDefinition>(diagnostics, objective?.Talk, objectiveSource, "talk"),
                AuthoringValues.OptionalText(objective?.Reach) is null
                    ? null
                    : new MapId(AuthoringValues.RequiredGuid(diagnostics, objective!.Reach, objectiveSource, "reach")),
                AuthoringValues.OptionalText(objective?.Variable),
                AuthoringValues.OptionalText(objective?.Label) is { } label
                    ? new LocalizationKey(label)
                    : LocalizationKey.Empty));
        }

        var rewards = new List<ItemStackDefinition>();
        foreach (var (reward, i) in (dto.Rewards ?? []).Select(static (reward, i) => (reward, i)))
        {
            var rewardSource = CompileSources.Entry(source, FormattableString.Invariant($"rewards[{i}]"));
            rewards.Add(new ItemStackDefinition(
                new ContentId<ItemDefinition>(AuthoringValues.RequiredGuid(diagnostics, reward?.Item, rewardSource, "item")),
                AuthoringValues.Int(diagnostics, reward?.Amount, rewardSource, "amount")));
        }

        return new QuestDefinition
        {
            Id = new ContentId<QuestDefinition>(id),
            Repeat = AuthoringValues.OptionalText(dto.Repeat) is null
                ? QuestRepeat.Never
                : AuthoringValues.Enum<QuestRepeat>(diagnostics, dto.Repeat, source, "repeat"),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            MinLevel = dto.MinLevel ?? 0,
            Requires = OptionalId<QuestDefinition>(diagnostics, dto.Requires, source, "requires"),
            Objectives = [.. objectives],
            Experience = dto.Experience ?? 0,
            Rewards = [.. rewards],
            StartConditions = MapConditions(diagnostics, dto.StartConditions, source, "startConditions"),
            CompleteConditions = MapConditions(diagnostics, dto.CompleteConditions, source, "completeConditions"),
        };
    }

    private static ContentId<T>? OptionalId<T>(
        CompileDiagnosticBag diagnostics,
        string? text,
        string source,
        string field)
        where T : Definition<T> =>
        AuthoringValues.OptionalGuid(diagnostics, text, source, field) is { } value && value != Guid.Empty
            ? new ContentId<T>(value)
            : null;

    private static ShopDefinition? MapShop(
        ShopDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A shop entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var items = new List<ShopItem>(dto.Items?.Count ?? 0);
        if (dto.Items is { } itemDtos)
        {
            for (var i = 0; i < itemDtos.Count; i++)
            {
                var itemSource = CompileSources.Entry(source, FormattableString.Invariant($"items[{i}]"));
                var entry = itemDtos[i];
                items.Add(new ShopItem(
                    new ContentId<ItemDefinition>(
                        AuthoringValues.RequiredGuid(diagnostics, entry?.Item, itemSource, "item")),
                    AuthoringValues.Int(diagnostics, entry?.BuyPrice, itemSource, "buyPrice"),
                    AuthoringValues.Int(diagnostics, entry?.SellPrice, itemSource, "sellPrice")));
            }
        }

        return new ShopDefinition
        {
            Id = new ContentId<ShopDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Items = [.. items],
            OpenHour = Math.Clamp(dto.OpenHour ?? 0, 0, 23),
            CloseHour = Math.Clamp(dto.CloseHour ?? 0, 0, 23),
            EntryConditions = MapConditions(diagnostics, dto.EntryConditions, source, "entryConditions"),
            BuyConditions = MapConditions(diagnostics, dto.BuyConditions, source, "buyConditions"),
        };
    }

    private static TilesetDefinition? MapTileset(
        TilesetDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A tileset entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var tiles = new List<TilesetTile>(dto.Tiles?.Count ?? 0);
        if (dto.Tiles is { } tileDtos)
        {
            for (var i = 0; i < tileDtos.Count; i++)
            {
                var tileSource = CompileSources.Entry(source, FormattableString.Invariant($"tiles[{i}]"));
                var tile = tileDtos[i];
                tiles.Add(new TilesetTile(
                    AuthoringValues.Int(diagnostics, tile?.Index, tileSource, "index"),
                    AuthoringValues.Int(diagnostics, tile?.SourceX, tileSource, "sourceX"),
                    AuthoringValues.Int(diagnostics, tile?.SourceY, tileSource, "sourceY"),
                    AuthoringValues.Int(diagnostics, tile?.Width, tileSource, "width"),
                    AuthoringValues.Int(diagnostics, tile?.Height, tileSource, "height"),
                    AuthoringValues.Bool(diagnostics, tile?.Blocked, tileSource, "blocked"),
                    MapTileFlags(diagnostics, tile?.Flags, tileSource)));
            }
        }

        var autotiles = new List<AutotileDefinition>(dto.Autotiles?.Count ?? 0);
        if (dto.Autotiles is { } autotileDtos)
        {
            for (var i = 0; i < autotileDtos.Count; i++)
            {
                var autotileSource = CompileSources.Entry(source, FormattableString.Invariant($"autotiles[{i}]"));
                var autotile = autotileDtos[i];
                autotiles.Add(new AutotileDefinition
                {
                    Name = AuthoringValues.Text(diagnostics, autotile?.Name, autotileSource, "name"),
                    Layout = AuthoringValues.Enum<AutotileLayout>(
                        diagnostics,
                        autotile?.Layout,
                        autotileSource,
                        "layout"),
                    Tiles = autotile?.Tiles is { } tileIndices ? [.. tileIndices] : [],
                });
            }
        }

        return new TilesetDefinition
        {
            Id = new ContentId<TilesetDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Texture = new AssetId(AuthoringValues.RequiredGuid(diagnostics, dto.Texture, source, "texture")),
            TileWidth = AuthoringValues.Int(diagnostics, dto.TileWidth, source, "tileWidth"),
            TileHeight = AuthoringValues.Int(diagnostics, dto.TileHeight, source, "tileHeight"),
            Tiles = [.. tiles],
            Autotiles = [.. autotiles],
        };
    }

    private static Vitals MapVitals(
        CompileDiagnosticBag diagnostics,
        VitalsDto? dto,
        string source,
        string field)
    {
        return new Vitals(
            AuthoringValues.Int(diagnostics, dto?.Hp, source, FormattableString.Invariant($"{field}.hp")),
            AuthoringValues.Int(diagnostics, dto?.Mp, source, FormattableString.Invariant($"{field}.mp")),
            AuthoringValues.Int(diagnostics, dto?.MaxHp, source, FormattableString.Invariant($"{field}.maxHp")),
            AuthoringValues.Int(diagnostics, dto?.MaxMp, source, FormattableString.Invariant($"{field}.maxMp")));
    }

    private static TilePosition MapPosition(
        CompileDiagnosticBag diagnostics,
        PositionDto? dto,
        string source,
        string field)
    {
        return new TilePosition(
            AuthoringValues.Int(diagnostics, dto?.X, source, FormattableString.Invariant($"{field}.x")),
            AuthoringValues.Int(diagnostics, dto?.Y, source, FormattableString.Invariant($"{field}.y")));
    }

    private static LocalizationKey? ToKey(string? text) => text is null ? null : new LocalizationKey(text);

    private static System.Collections.Immutable.ImmutableArray<ItemStackDefinition> MapStartingItems(
        CompileDiagnosticBag diagnostics,
        List<ItemStackDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var items = new ItemStackDefinition[dtos.Count];
        for (var i = 0; i < dtos.Count; i++)
        {
            var itemSource = CompileSources.Entry(source, FormattableString.Invariant($"startingItems[{i}]"));
            items[i] = new ItemStackDefinition(
                new ContentId<ItemDefinition>(
                    AuthoringValues.RequiredGuid(diagnostics, dtos[i]?.Item, itemSource, "item")),
                AuthoringValues.Int(diagnostics, dtos[i]?.Amount, itemSource, "amount"));
        }

        return [.. items];
    }

    private static System.Collections.Immutable.ImmutableArray<AttributeModifier> MapModifiers(
        CompileDiagnosticBag diagnostics,
        List<ModifierDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var modifiers = new AttributeModifier[dtos.Count];
        for (var i = 0; i < dtos.Count; i++)
        {
            var modifierSource = CompileSources.Entry(source, FormattableString.Invariant($"modifiers[{i}]"));
            modifiers[i] = new AttributeModifier(
                AuthoringValues.Enum<AttributeKind>(
                    diagnostics,
                    dtos[i]?.Kind,
                    modifierSource,
                    "kind"),
                AuthoringValues.Int(diagnostics, dtos[i]?.Amount, modifierSource, "amount"),
                dtos[i]?.Percent ?? false,
                dtos[i]?.PerLevel ?? false);
        }

        return [.. modifiers];
    }

    private static System.Collections.Immutable.ImmutableArray<Effect> MapEffects(
        CompileDiagnosticBag diagnostics,
        List<JsonElement>? dtos,
        string source,
        EffectRegistry registry)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var effects = System.Collections.Immutable.ImmutableArray.CreateBuilder<Effect>(dtos.Count);
        for (var i = 0; i < dtos.Count; i++)
        {
            var effectSource = FormattableString.Invariant($"{source}#effects[{i}]");
            var effect = MapEffect(diagnostics, dtos[i], effectSource, registry);
            if (effect is not null)
            {
                effects.Add(effect);
            }
        }

        return effects.ToImmutable();
    }

    private static Effect? MapEffect(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string source,
        EffectRegistry registry)
    {
        if (dto.ValueKind != JsonValueKind.Object)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The effect entry is not an object.",
                source,
                "Write an effect object with a 'type' field.");
            return null;
        }

        if (!dto.TryGetProperty("type", out var typeElement)
            || typeElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(typeElement.GetString()))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The field 'type' is required for every effect.",
                source,
                FormattableString.Invariant(
                    $"Set 'type' to one of: {string.Join(", ", registry.Names)}."));
            return null;
        }

        var typeName = typeElement.GetString()!;
        if (!registry.TryGetType(typeName, out var effectType))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.UnknownEffectType,
                FormattableString.Invariant(
                    $"The effect type '{typeName}' is not registered by the content model."),
                source,
                FormattableString.Invariant(
                    $"Use one of: {string.Join(", ", registry.Names)}, or pass a registry that registers this module effect."));
            return null;
        }

        Effect? mapped = MapEffectBody(diagnostics, dto, source, registry, effectType, typeName);
        if (mapped is null)
        {
            return null;
        }

        var target = EffectTarget.Target;
        if (dto.TryGetProperty("target", out var targetEl) && targetEl.ValueKind == JsonValueKind.String)
        {
            if (!Enum.TryParse<EffectTarget>(targetEl.GetString(), ignoreCase: true, out target))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    $"Unknown effect target '{targetEl.GetString()}'.",
                    source,
                    "Use Target, Self, AreaEnemies, AreaAllies, AreaAll, or Party.");
            }
        }

        var areaRadiusTiles = dto.TryGetProperty("areaRadiusTiles", out var radiusEl) && radiusEl.TryGetInt32(out var r)
            ? Math.Max(0, r)
            : 0;
        var chancePercent = dto.TryGetProperty("chancePercent", out var chanceEl) && chanceEl.TryGetInt32(out var ch)
            ? Math.Clamp(ch, 0, 100)
            : 100;

        string? amountFormula = null;
        if (dto.TryGetProperty("amountFormula", out var formulaEl) && formulaEl.ValueKind == JsonValueKind.String)
        {
            amountFormula = formulaEl.GetString();
            if (!string.IsNullOrWhiteSpace(amountFormula)
                && !CryBits.Content.Formulas.Formula.TryParse(amountFormula, out _, out var fErr))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    $"Invalid effect formula '{amountFormula}': {fErr?.Message}",
                    source,
                    "Fix the formula expression syntax.");
            }
        }

        var conditions = ImmutableArray<Condition>.Empty;
        if (dto.TryGetProperty("conditions", out var condEl) && condEl.ValueKind == JsonValueKind.Array)
        {
            if (!ConditionJson.TryReadList(condEl, 0, out conditions, out var cErr))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    cErr ?? "Invalid effect conditions.",
                    source,
                    "Fix the condition objects in 'conditions'.");
            }
        }

        var delayTicks = EffectOptionalInt(dto, "delayTicks", 0);
        var repeatCount = EffectOptionalInt(dto, "repeatCount", 0);
        var repeatIntervalTicks = EffectOptionalInt(dto, "repeatIntervalTicks", 0);

        return mapped with
        {
            Target = target,
            AreaRadiusTiles = areaRadiusTiles,
            ChancePercent = chancePercent,
            AmountFormula = string.IsNullOrWhiteSpace(amountFormula) ? null : amountFormula,
            Conditions = conditions,
            DelayTicks = delayTicks,
            RepeatCount = repeatCount,
            RepeatIntervalTicks = repeatIntervalTicks,
        };
    }

    private static Effect? MapEffectBody(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string source,
        EffectRegistry registry,
        Type effectType,
        string typeName)
    {
        if (effectType == typeof(DamageEffect))
        {
            return new DamageEffect(EffectAmount(diagnostics, dto, source))
            {
                DamageType = OptionalId<DamageTypeDefinition>(
                    diagnostics,
                    dto.TryGetProperty("damageType", out var damageType) && damageType.ValueKind == JsonValueKind.String
                        ? damageType.GetString()
                        : null,
                    source,
                    "damageType"),
            };
        }

        if (effectType == typeof(HealEffect))
        {
            return new HealEffect(EffectAmount(diagnostics, dto, source));
        }

        if (effectType == typeof(ChangeVitalEffect))
        {
            return new ChangeVitalEffect(
                EffectEnum<VitalKind>(diagnostics, dto, "vital", source),
                EffectAmount(diagnostics, dto, source));
        }

        if (effectType == typeof(GiveItemEffect))
        {
            return new GiveItemEffect(
                new CryBits.Core.Ids.ContentId<ItemDefinition>(
                    EffectGuid(diagnostics, dto, "item", source)),
                EffectInt(diagnostics, dto, "amount", source));
        }

        if (effectType == typeof(TakeItemEffect))
        {
            return new TakeItemEffect(
                new CryBits.Core.Ids.ContentId<ItemDefinition>(
                    EffectGuid(diagnostics, dto, "item", source)),
                EffectInt(diagnostics, dto, "amount", source));
        }

        if (effectType == typeof(GiveExperienceEffect))
        {
            return new GiveExperienceEffect(EffectLong(diagnostics, dto, "amount", source));
        }

        if (effectType == typeof(WarpEffect))
        {
            return new WarpEffect(
                new CryBits.Core.Ids.MapId(EffectGuid(diagnostics, dto, "map", source)),
                EffectPosition(diagnostics, dto, "position", source));
        }

        if (effectType == typeof(SetRespawnEffect))
        {
            return new SetRespawnEffect(
                new CryBits.Core.Ids.MapId(EffectGuid(diagnostics, dto, "map", source)),
                EffectPosition(diagnostics, dto, "position", source));
        }

        if (effectType == typeof(ApplyStatusEffect))
        {
            return new ApplyStatusEffect(
                EffectText(diagnostics, dto, "status", source),
                EffectInt(diagnostics, dto, "durationTicks", source));
        }

        if (effectType == typeof(LearnSpellEffect))
        {
            return new LearnSpellEffect(EffectText(diagnostics, dto, "spell", source));
        }

        if (effectType == typeof(DashEffect))
        {
            return new DashEffect(EffectInt(diagnostics, dto, "tiles", source));
        }

        if (effectType == typeof(RemoveStatusEffect))
        {
            var status = dto.TryGetProperty("status", out var stEl) && stEl.ValueKind == JsonValueKind.String
                ? stEl.GetString() ?? string.Empty
                : string.Empty;
            var category = dto.TryGetProperty("category", out var catEl) && catEl.ValueKind == JsonValueKind.String
                && Enum.TryParse<StatusCategory>(catEl.GetString(), ignoreCase: true, out var parsedCat)
                ? parsedCat
                : StatusCategory.None;
            if (string.IsNullOrWhiteSpace(status) && category == StatusCategory.None)
            {
                status = EffectText(diagnostics, dto, "status", source);
            }

            return new RemoveStatusEffect(status, category);
        }

        if (effectType == typeof(SetVariableEffect))
        {
            var key = EffectText(diagnostics, dto, "key", source);
            var scope = dto.TryGetProperty("scope", out var scEl) && scEl.ValueKind == JsonValueKind.String
                && Enum.TryParse<VariableScope>(scEl.GetString(), ignoreCase: true, out var sc)
                ? sc
                : VariableScope.Character;
            var op = dto.TryGetProperty("operation", out var opEl) && opEl.ValueKind == JsonValueKind.String
                && Enum.TryParse<VariableOperation>(opEl.GetString(), ignoreCase: true, out var parsedOp)
                ? parsedOp
                : VariableOperation.Set;
            var value = dto.TryGetProperty("value", out var vEl) && vEl.TryGetInt64(out var v) ? v : 1L;
            var maxValue = dto.TryGetProperty("maxValue", out var mvEl) && mvEl.TryGetInt64(out var mv) ? mv : 0L;
            return new SetVariableEffect(key, scope, op, value, maxValue);
        }

        if (effectType == typeof(FullRestoreEffect))
        {
            return new FullRestoreEffect();
        }

        if (effectType == typeof(DrainEffect))
        {
            var amount = EffectAmount(diagnostics, dto, source);
            var healPercent = EffectOptionalInt(dto, "healPercent", 100);
            return new DrainEffect(amount, Math.Clamp(healPercent, 0, 200));
        }

        if (effectType == typeof(ReviveEffect))
        {
            return new ReviveEffect(Math.Clamp(EffectOptionalInt(dto, "hpPercent", 100), 1, 100));
        }

        if (effectType == typeof(GiveStatPointsEffect))
        {
            return new GiveStatPointsEffect(EffectInt(diagnostics, dto, "amount", source));
        }

        if (effectType == typeof(ChangeClassEffect))
        {
            var text = EffectText(diagnostics, dto, "class", source);
            return new ChangeClassEffect(new ContentId<ClassDefinition>(
                AuthoringValues.RequiredGuid(diagnostics, text, source, "class")));
        }

        if (effectType == typeof(PlayVisualEffect))
        {
            var text = EffectText(diagnostics, dto, "visual", source);
            return new PlayVisualEffect(new ContentId<VisualEffectDefinition>(
                AuthoringValues.RequiredGuid(diagnostics, text, source, "visual")));
        }

        if (effectType == typeof(ResetStatsEffect))
        {
            return new ResetStatsEffect();
        }

        if (!registry.TryGetCodec(effectType, out var codec))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant(
                    $"The effect type '{typeName}' is registered without an authoring codec."),
                source,
                "Register the effect with an effect codec that reads and writes its fields.");
            return null;
        }

        var fields = ReadEffectFields(diagnostics, dto, source);
        if (fields is null)
        {
            return null;
        }

        try
        {
            return codec.ReadFields(fields);
        }
        catch (FormatException exception)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                exception.Message,
                source,
                "Correct the effect fields named by the message and recompile.");
            return null;
        }
    }

    private static EffectFields? ReadEffectFields(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string source)
    {
        var builder = new EffectFieldsBuilder();
        var valid = true;
        foreach (var property in dto.EnumerateObject())
        {
            if (string.Equals(property.Name, "type", StringComparison.Ordinal))
            {
                continue;
            }

            switch (property.Value.ValueKind)
            {
                case JsonValueKind.Number when property.Value.TryGetInt64(out var integer):
                    builder.AddLong(property.Name, integer);
                    break;

                case JsonValueKind.True:
                    builder.AddBool(property.Name, true);
                    break;

                case JsonValueKind.False:
                    builder.AddBool(property.Name, false);
                    break;

                case JsonValueKind.String:
                    builder.AddText(property.Name, property.Value.GetString()!);
                    break;

                default:
                    diagnostics.Error(
                        CompileDiagnosticCodes.InvalidValue,
                        FormattableString.Invariant(
                            $"The effect field '{property.Name}' is not an integer, boolean, or string."),
                        source,
                        "Use a primitive effect field value.");
                    valid = false;
                    break;
            }
        }

        if (!valid)
        {
            return null;
        }

        try
        {
            return builder.Build();
        }
        catch (FormatException exception)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                exception.Message,
                source,
                "Name every effect field once.");
            return null;
        }
    }

    private static bool TryEffectProperty(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string name,
        string source,
        out JsonElement value)
    {
        if (dto.TryGetProperty(name, out value))
        {
            return true;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"The field '{name}' is required."),
            source,
            FormattableString.Invariant($"Set '{name}' to a value."));
        return false;
    }

    // A formula replaces the fixed amount, so the amount is only required without one.
    private static int EffectAmount(CompileDiagnosticBag diagnostics, JsonElement dto, string source) =>
        dto.TryGetProperty("amountFormula", out _)
            ? EffectOptionalInt(dto, "amount", 0)
            : EffectInt(diagnostics, dto, "amount", source);

    private static int EffectOptionalInt(JsonElement dto, string name, int fallback) =>
        dto.TryGetProperty(name, out var prop) && prop.TryGetInt32(out var value) ? value : fallback;

    private static int EffectInt(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string name,
        string source)
    {
        var value = EffectLong(diagnostics, dto, name, source);
        if (value is < int.MinValue or > int.MaxValue)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant(
                    $"The field '{name}' integer is outside the 32-bit range."),
                source,
                "Use a value between -2147483648 and 2147483647.");
            return 0;
        }

        return (int)value;
    }

    private static long EffectLong(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string name,
        string source)
    {
        if (!TryEffectProperty(diagnostics, dto, name, source, out var value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var integer))
        {
            return integer;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"The field '{name}' requires an integer."),
            source,
            FormattableString.Invariant($"Set '{name}' to an integer."));
        return 0;
    }

    private static string EffectText(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string name,
        string source)
    {
        if (!TryEffectProperty(diagnostics, dto, name, source, out var value))
        {
            return string.Empty;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"The field '{name}' is required."),
            source,
            FormattableString.Invariant($"Set '{name}' to a non-empty value."));
        return string.Empty;
    }

    private static Guid EffectGuid(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string name,
        string source)
    {
        if (!TryEffectProperty(diagnostics, dto, name, source, out var value))
        {
            return Guid.Empty;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            // An unpicked reference loads, so the validator can point at it and the project still opens.
            return Guid.TryParse(value.GetString(), out var picked) && picked == Guid.Empty
                ? Guid.Empty
                : AuthoringValues.RequiredGuid(diagnostics, value.GetString(), source, name);
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidId,
            FormattableString.Invariant($"The field '{name}' requires a UUID."),
            source,
            FormattableString.Invariant($"Add a canonical UUID to '{name}'."));
        return Guid.Empty;
    }

    private static TEnum EffectEnum<TEnum>(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string name,
        string source)
        where TEnum : struct, Enum
    {
        if (!TryEffectProperty(diagnostics, dto, name, source, out var value))
        {
            return default;
        }

        if (value.ValueKind == JsonValueKind.String
            && AuthoringValues.TryParseEnum<TEnum>(value.GetString(), out var parsed))
        {
            return parsed;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.UnknownEnum,
            FormattableString.Invariant(
                $"The field '{name}' holds '{value.ToString()}', which the content model does not define."),
            source,
            FormattableString.Invariant(
                $"Use one of: {string.Join(", ", Enum.GetNames<TEnum>())}."));
        return default;
    }

    private static TilePosition EffectPosition(
        CompileDiagnosticBag diagnostics,
        JsonElement dto,
        string name,
        string source)
    {
        if (!TryEffectProperty(diagnostics, dto, name, source, out var value))
        {
            return default;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The field '{name}' requires an object with 'x' and 'y'."),
                source,
                FormattableString.Invariant($"Set '{name}' to an object with 'x' and 'y'."));
            return default;
        }

        return new TilePosition(
            EffectInt(diagnostics, value, "x", source),
            EffectInt(diagnostics, value, "y", source));
    }

    private static LootTableDefinition? MapLootTable(LootTableDto? dto, string source, CompileDiagnosticBag diagnostics)
    {
        if (dto is null)
        {
            throw new InvalidOperationException("A loot table entry is null.");
        }

        var id = AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var entries = new List<LootTableEntry>(dto.Entries?.Count ?? 0);
        for (var i = 0; i < (dto.Entries?.Count ?? 0); i++)
        {
            var row = dto.Entries![i];
            var rowSource = CompileSources.Entry(source, FormattableString.Invariant($"entries[{i}]"));
            entries.Add(new LootTableEntry
            {
                Item = OptionalId<ItemDefinition>(diagnostics, row?.Item, rowSource, "item"),
                Table = OptionalId<LootTableDefinition>(diagnostics, row?.Table, rowSource, "table"),
                Weight = row?.Weight ?? 0,
                ChancePerMille = row?.ChancePerMille ?? 1000,
                MinAmount = row?.MinAmount ?? 1,
                MaxAmount = row?.MaxAmount ?? 1,
                Conditions = MapConditions(diagnostics, row?.Conditions, rowSource, "conditions"),
            });
        }

        return new LootTableDefinition
        {
            Id = new ContentId<LootTableDefinition>(id),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, dto.Name, source, "name")),
            Description = ToKey(AuthoringValues.OptionalText(dto.Description)),
            Rolls = dto.Rolls ?? 1,
            NoRepeats = dto.NoRepeats ?? false,
            Entries = [.. entries],
        };
    }

    private static System.Collections.Immutable.ImmutableArray<LootEntry> MapDrops(
        CompileDiagnosticBag diagnostics,
        List<LootEntryDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var drops = new LootEntry[dtos.Count];
        for (var i = 0; i < dtos.Count; i++)
        {
            var dropSource = CompileSources.Entry(source, FormattableString.Invariant($"drops[{i}]"));
            drops[i] = new LootEntry(
                new ContentId<ItemDefinition>(
                    AuthoringValues.RequiredGuid(diagnostics, dtos[i]?.Item, dropSource, "item")),
                AuthoringValues.Int(diagnostics, dtos[i]?.ChancePerMille, dropSource, "chancePerMille"),
                AuthoringValues.Int(diagnostics, dtos[i]?.MinAmount, dropSource, "minAmount"),
                AuthoringValues.Int(diagnostics, dtos[i]?.MaxAmount, dropSource, "maxAmount"));
        }

        return [.. drops];
    }

    /// <summary>Parses the textual flags of a tileset tile.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="flags">The authored flag names, or <see langword="null"/> for none.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <returns>The combined flags.</returns>
    internal static TileFlags MapTileFlags(
        CompileDiagnosticBag diagnostics,
        List<string>? flags,
        string source)
    {
        var result = TileFlags.None;
        if (flags is null)
        {
            return result;
        }

        foreach (var name in flags)
        {
            if (AuthoringValues.TryParseEnum<TileFlags>(name, out var flag))
            {
                result |= flag;
            }
            else
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.UnknownEnum,
                    FormattableString.Invariant($"The tile flag '{name}' is not defined by the content model."),
                    source,
                    FormattableString.Invariant(
                        $"Use one of: {string.Join(", ", Enum.GetNames<TileFlags>())}."));
            }
        }

        return result;
    }

    /// <summary>Runs one entry mapping and converts a constructor rejection into a diagnostic.</summary>
    private static bool TryMap<T>(
        string source,
        CompileDiagnosticBag diagnostics,
        Func<T?> map,
        out T value)
        where T : class
    {
        try
        {
            var mapped = map();
            if (mapped is null)
            {
                value = null!;
                return false;
            }

            value = mapped;
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The entry is not valid {typeof(T).Name} content."),
                source,
                "Correct the fields of the entry and recompile.");
            value = default!;
            return false;
        }
    }
}
