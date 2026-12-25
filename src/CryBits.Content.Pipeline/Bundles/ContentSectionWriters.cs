using CryBits.Content.Serialization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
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

    /// <summary>Encodes the definitions section.</summary>
    /// <param name="definitions">The definition set.</param>
    /// <param name="effects">The effect registry that serializes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteDefinitions(DefinitionSet definitions, EffectRegistry? effects = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var registry = effects ?? EffectRegistry.BuiltIn;

        var writer = new SectionWriter(4096);
        writer.WriteUInt32(DefinitionsMagic);
        writer.WriteUInt16(8);
        writer.WriteUInt16(0);

        writer.WriteUInt32(checked((uint)definitions.Classes.Count));
        foreach (var definition in definitions.Classes.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteGuid(definition.Sprite.Value);
            WriteOptionalGuid(writer, definition.FemaleSprite?.Value);
            writer.WriteUInt16(checked((ushort)definition.AllowedGenders));
            WriteStats(writer, definition.BaseStats);
            WriteVitals(writer, definition.BaseVitals);
            writer.WriteUInt32(checked((uint)definition.StartingItems.Length));
            foreach (var stack in definition.StartingItems)
            {
                writer.WriteGuid(stack.Item.Value);
                writer.WriteInt32(stack.Amount);
            }

            writer.WriteGuid(definition.StartMap.Value);
            writer.WriteInt32(definition.StartPosition.X);
            writer.WriteInt32(definition.StartPosition.Y);
            writer.WriteByte((byte)definition.StartDirection);
            WriteLooks(writer, definition.Looks);
            WriteResistances(writer, definition.Resistances);
            WriteModifiers(writer, definition.Modifiers);
            WriteStatModifiers(writer, definition.StatModifiers);
            writer.WriteBool(definition.Locked);
            WriteOptionalGuid(writer, definition.ParentClass?.Value);
            writer.WriteInt32(definition.RequiredLevel);
            writer.WriteBool(definition.KeepLevelOnChange);
            writer.WriteBool(definition.ResetStatsOnChange);
            writer.WriteBool(definition.StatPointsPerLevel is not null);
            writer.WriteInt32(definition.StatPointsPerLevel ?? 0);
            writer.WriteString(definition.ExperienceFormula ?? string.Empty);
            writer.WriteUInt32(checked((uint)definition.ExperienceTable.Length));
            foreach (var threshold in definition.ExperienceTable)
            {
                writer.WriteUInt64(checked((ulong)threshold));
            }

            writer.WriteUInt32(checked((uint)definition.LevelRewards.Length));
            foreach (var reward in definition.LevelRewards)
            {
                writer.WriteInt32(reward.Level);
                writer.WriteInt32(reward.StatPoints);
                WriteEffectList(writer, reward.Effects, registry);
            }
        }

        writer.WriteUInt32(checked((uint)definitions.Items.Count));
        foreach (var definition in definitions.Items.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteGuid(definition.Icon.Value);
            writer.WriteUInt16((ushort)definition.Kind);
            writer.WriteBool(definition.Stackable);
            writer.WriteInt32(definition.MaxStack);
            writer.WriteUInt16(checked((ushort)(definition.EquipSlot is { } slot ? (int)slot + 1 : 0)));
            WriteOptionalGuid(writer, definition.RequiredClass?.Value);
            writer.WriteInt32(definition.Price);
            writer.WriteUInt64(checked((ulong)definition.PotionExperience));
            WriteModifiers(writer, definition.Modifiers);

            writer.WriteUInt32(checked((uint)definition.Effects.Length));
            foreach (var effect in definition.Effects)
            {
                WriteEffect(writer, effect, registry);
            }

            WriteItemAppearance(writer, definition.Appearance);
            WriteOptionalGuid(writer, definition.EquipSlotId?.Value);
            WriteOptionalGuid(writer, definition.Category?.Value);
            WriteOptionalGuid(writer, definition.Rarity?.Value);
            WriteOptionalGuid(writer, definition.DamageType?.Value);
            WriteStatModifiers(writer, definition.StatModifiers);
            WriteResistances(writer, definition.Resistances);
            writer.WriteString(ConditionJson.SerializeList(definition.UseConditions));
            WriteWeapon(writer, definition.Weapon);
        }

        writer.WriteUInt32(checked((uint)definitions.Npcs.Count));
        foreach (var definition in definitions.Npcs.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteGuid(definition.Sprite.Value);
            writer.WriteUInt16((ushort)definition.Behavior);
            WriteStats(writer, definition.Stats);
            WriteVitals(writer, definition.Vitals);
            writer.WriteInt32(definition.AggroRangeTiles);
            writer.WriteInt32(definition.MovementSpeed);
            writer.WriteUInt64(checked((ulong)definition.ExperienceReward));
            writer.WriteUInt32(checked((uint)definition.Drops.Length));
            foreach (var drop in definition.Drops)
            {
                writer.WriteGuid(drop.Item.Value);
                writer.WriteInt32(drop.ChancePerMille);
                writer.WriteInt32(drop.MinAmount);
                writer.WriteInt32(drop.MaxAmount);
            }

            WriteOptionalString(writer, definition.Dialogue);
            WriteOptionalGuid(writer, definition.Shop?.Value);
            writer.WriteInt32(definition.RespawnSeconds);
            writer.WriteInt32((int)definition.Appears);
            WriteResistances(writer, definition.Resistances);
            writer.WriteInt32(definition.Level);
            writer.WriteUInt32(checked((uint)definition.Spells.Length));
            foreach (var spell in definition.Spells)
            {
                writer.WriteGuid(spell.Value);
            }

            writer.WriteUInt32(checked((uint)definition.LootTables.Length));
            foreach (var table in definition.LootTables)
            {
                writer.WriteGuid(table.Value);
            }

            WriteOptionalString(writer, definition.Title);
            writer.WriteByte(definition.Tint.R);
            writer.WriteByte(definition.Tint.G);
            writer.WriteByte(definition.Tint.B);
            writer.WriteByte(definition.Tint.A);
            writer.WriteBool(definition.Unattackable);
            writer.WriteBool(definition.Boss);
            writer.WriteBool(definition.LootEveryKill);
            writer.WriteString(definition.Faction);
            writer.WriteUInt32(checked((uint)definition.Enemies.Length));
            foreach (var enemy in definition.Enemies)
            {
                writer.WriteString(enemy);
            }

            WriteWeapon(writer, definition.Weapon);
            WriteOptionalGuid(writer, definition.RareVersion?.Value);
            writer.WriteInt32(definition.RareChancePerMille);
            writer.WriteInt32(definition.LeashTiles);
            writer.WriteUInt32(checked((uint)definition.Rules.Length));
            foreach (var rule in definition.Rules)
            {
                writer.WriteByte((byte)rule.When);
                writer.WriteInt32(rule.Value);
                writer.WriteByte((byte)rule.Do);
                writer.WriteInt32(rule.Amount);
                WriteOptionalGuid(writer, rule.Spell?.Value);
                WriteOptionalGuid(writer, rule.Npc?.Value);
                writer.WriteString(rule.Text.Value);
                writer.WriteInt32(rule.CooldownSeconds);
            }
        }

        writer.WriteUInt32(checked((uint)definitions.Shops.Count));
        foreach (var definition in definitions.Shops.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteUInt32(checked((uint)definition.Items.Length));
            foreach (var item in definition.Items)
            {
                writer.WriteGuid(item.Item.Value);
                writer.WriteInt32(item.BuyPrice);
                writer.WriteInt32(item.SellPrice);
            }

            writer.WriteInt32(definition.OpenHour);
            writer.WriteInt32(definition.CloseHour);
            writer.WriteString(ConditionJson.SerializeList(definition.EntryConditions));
            writer.WriteString(ConditionJson.SerializeList(definition.BuyConditions));
        }

        writer.WriteUInt32(checked((uint)definitions.Tilesets.Count));
        foreach (var definition in definitions.Tilesets.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteGuid(definition.Texture.Value);
            writer.WriteInt32(definition.TileWidth);
            writer.WriteInt32(definition.TileHeight);
            writer.WriteUInt32(checked((uint)definition.Tiles.Length));
            foreach (var tile in definition.Tiles)
            {
                writer.WriteInt32(tile.Index);
                writer.WriteInt32(tile.SourceX);
                writer.WriteInt32(tile.SourceY);
                writer.WriteInt32(tile.Width);
                writer.WriteInt32(tile.Height);
                writer.WriteBool(tile.Blocked);
                writer.WriteByte((byte)tile.Flags);
            }

            writer.WriteUInt32(checked((uint)definition.Autotiles.Length));
            foreach (var autotile in definition.Autotiles)
            {
                writer.WriteString(autotile.Name);
                writer.WriteByte((byte)autotile.Layout);
                writer.WriteUInt32(checked((uint)autotile.Tiles.Length));
                foreach (var tileIndex in autotile.Tiles)
                {
                    writer.WriteInt32(tileIndex);
                }
            }
        }

        WriteDialogues(writer, definitions.Get<DialogueDefinition>(), registry);
        WriteQuests(writer, definitions.Get<QuestDefinition>());
        foreach (var definition in definitions.Npcs.All)
        {
            WriteOptionalGuid(writer, definition.Conversation?.Value);
        }

        WriteStats(writer, definitions.Stats);
        WriteVitals(writer, definitions.Vitals);
        WriteEquipmentSlots(writer, definitions.EquipmentSlots);
        WriteItemCategories(writer, definitions.ItemCategories);
        WriteDamageTypes(writer, definitions.DamageTypes);
        WriteRarities(writer, definitions.Rarities);
        WriteWeathers(writer, definitions.Weathers);
        WriteVariables(writer, definitions.Variables);
        WriteStatuses(writer, definitions.Statuses, registry);
        WriteSpells(writer, definitions.Spells, registry);
        WriteLootTables(writer, definitions.LootTables);
        WriteEvents(writer, definitions.Events, registry);
        WriteVisualEffects(writer, definitions.VisualEffects);

        return writer.ToArray();
    }

    private static void WriteVisualEffects(SectionWriter writer, DefinitionCatalog<VisualEffectDefinition> effects)
    {
        writer.WriteUInt32(checked((uint)effects.Count));
        foreach (var definition in effects.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteUInt32(checked((uint)definition.Particles.Length));
            foreach (var group in definition.Particles)
            {
                WriteOptionalGuid(writer, group.Picture?.Value);
                writer.WriteByte((byte)group.Anchor);
                writer.WriteInt32(group.OffsetX);
                writer.WriteInt32(group.OffsetY);
                writer.WriteInt32(group.StartMs);
                writer.WriteInt32(group.EmitMs);
                writer.WriteInt32(group.Count);
                writer.WriteInt32(group.LifeMs);
                writer.WriteInt32(group.AreaRadius);
                writer.WriteInt32(group.Direction);
                writer.WriteInt32(group.Spread);
                writer.WriteInt32(group.Speed);
                writer.WriteInt32(group.Gravity);
                writer.WriteInt32(group.SizeStart);
                writer.WriteInt32(group.SizeEnd);
                WriteTint(writer, group.ColorStart);
                WriteTint(writer, group.ColorEnd);
                writer.WriteBool(group.Follows);
                writer.WriteBool(group.Turns);
                writer.WriteBool(group.Additive);
                writer.WriteByte((byte)group.Depth);
                writer.WriteBool(group.GlowsInDark);
            }

            writer.WriteUInt32(checked((uint)definition.Pictures.Length));
            foreach (var picture in definition.Pictures)
            {
                writer.WriteGuid(picture.Picture.Value);
                writer.WriteInt32(picture.Columns);
                writer.WriteInt32(picture.Rows);
                writer.WriteInt32(picture.FrameMs);
                writer.WriteInt32(picture.StartMs);
                writer.WriteInt32(picture.DurationMs);
                writer.WriteByte((byte)picture.Anchor);
                writer.WriteInt32(picture.OffsetX);
                writer.WriteInt32(picture.OffsetY);
                writer.WriteInt32(picture.ScalePercent);
                WriteTint(writer, picture.Tint);
                writer.WriteBool(picture.Additive);
                writer.WriteByte((byte)picture.Depth);
                writer.WriteBool(picture.GlowsInDark);
                writer.WriteBool(picture.Follows);
                writer.WriteBool(picture.Turns);
            }

            writer.WriteInt32(definition.LightRadius);
            WriteTint(writer, definition.LightColor);
            writer.WriteInt32(definition.LightStartMs);
            writer.WriteInt32(definition.LightMs);
            writer.WriteBool(definition.LightFlickers);
            writer.WriteInt32(definition.ShakePixels);
            writer.WriteInt32(definition.ShakeMs);
            writer.WriteInt32(definition.FlashOpacity);
            WriteTint(writer, definition.FlashColor);
            writer.WriteInt32(definition.FlashMs);
            WriteOptionalGuid(writer, definition.Sound?.Value);
            writer.WriteInt32(definition.SoundDelayMs);
            writer.WriteByte((byte)definition.Priority);
            writer.WriteByte((byte)definition.Moment);
            writer.WriteInt32(definition.HitStopMs);
            writer.WriteInt32(definition.PushPixels);
            writer.WriteInt32(definition.VictimFlashMs);
        }
    }

    private static void WriteLootTables(SectionWriter writer, DefinitionCatalog<LootTableDefinition> tables)
    {
        writer.WriteUInt32(checked((uint)tables.Count));
        foreach (var definition in tables.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteInt32(definition.Rolls);
            writer.WriteBool(definition.NoRepeats);
            writer.WriteUInt32(checked((uint)definition.Entries.Length));
            foreach (var entry in definition.Entries)
            {
                WriteOptionalGuid(writer, entry.Item?.Value);
                WriteOptionalGuid(writer, entry.Table?.Value);
                writer.WriteInt32(entry.Weight);
                writer.WriteInt32(entry.ChancePerMille);
                writer.WriteInt32(entry.MinAmount);
                writer.WriteInt32(entry.MaxAmount);
                writer.WriteString(ConditionJson.SerializeList(entry.Conditions));
            }
        }
    }

    private static void WriteStats(SectionWriter writer, DefinitionCatalog<StatDefinition> stats)
    {
        writer.WriteUInt32(checked((uint)stats.Count));
        foreach (var definition in stats.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteString(definition.Key);
            WriteOptionalString(writer, definition.ShortName);
            WriteOptionalGuid(writer, definition.Icon?.Value);
            writer.WriteInt32(definition.Minimum);
            writer.WriteInt32(definition.Maximum);
            writer.WriteInt32(definition.StartingValue);
            writer.WriteBool(definition.Spendable);
            writer.WriteBool(definition.Formula is not null);
            if (definition.Formula is { } formula)
            {
                writer.WriteString(formula);
            }

            writer.WriteInt32(definition.SortOrder);
        }
    }

    private static void WriteVitals(SectionWriter writer, DefinitionCatalog<VitalDefinition> vitals)
    {
        writer.WriteUInt32(checked((uint)vitals.Count));
        foreach (var definition in vitals.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteString(definition.Key);
            WriteOptionalString(writer, definition.ShortName);
            WriteOptionalGuid(writer, definition.Icon?.Value);
            WriteTint(writer, definition.Color);
            writer.WriteInt32(definition.Maximum);
            writer.WriteInt32(definition.StartingAmount);
            writer.WriteByte((byte)definition.AtZero);
            writer.WriteBool(definition.ZeroEventKey is not null);
            if (definition.ZeroEventKey is { } eventKey)
            {
                writer.WriteString(eventKey);
            }

            WriteRegen(writer, definition.CombatRegen);
            WriteRegen(writer, definition.RestingRegen);
            WriteRegen(writer, definition.MovingRegen);
            writer.WriteInt32(definition.DecayAmount);
            writer.WriteInt32(definition.DecayIntervalTicks);
            writer.WriteInt32(definition.SortOrder);
        }
    }

    private static void WriteRegen(SectionWriter writer, VitalRegenRules rules)
    {
        writer.WriteInt32(rules.Amount);
        writer.WriteInt32(rules.PercentPerMille);
        writer.WriteInt32(rules.IntervalTicks);
    }

    private static void WriteEquipmentSlots(SectionWriter writer, DefinitionCatalog<EquipmentSlotDefinition> slots)
    {
        writer.WriteUInt32(checked((uint)slots.Count));
        foreach (var definition in slots.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteString(definition.Key);
            WriteOptionalString(writer, definition.ShortName);
            WriteOptionalGuid(writer, definition.Icon?.Value);
            writer.WriteInt32(definition.Position);
            writer.WriteUInt32(checked((uint)definition.Categories.Length));
            foreach (var category in definition.Categories)
            {
                writer.WriteGuid(category.Value);
            }

            writer.WriteInt32(definition.Copies);
            writer.WriteByte((byte)definition.LookRole);
            writer.WriteInt32(definition.RequiredLevel);
            writer.WriteBool(definition.RequiredStatKey is not null);
            if (definition.RequiredStatKey is { } requiredStatKey)
            {
                writer.WriteString(requiredStatKey);
            }

            writer.WriteInt32(definition.RequiredStatValue);
            writer.WriteInt32(definition.SortOrder);
        }
    }

    private static void WriteItemCategories(SectionWriter writer, DefinitionCatalog<ItemCategoryDefinition> categories)
    {
        writer.WriteUInt32(checked((uint)categories.Count));
        foreach (var definition in categories.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteString(definition.Key);
            WriteOptionalGuid(writer, definition.Icon?.Value);
            WriteOptionalGuid(writer, definition.Parent?.Value);
            writer.WriteInt32(definition.SortOrder);
            writer.WriteBool(definition.ShowAsFilter);
        }
    }

    private static void WriteDamageTypes(SectionWriter writer, DefinitionCatalog<DamageTypeDefinition> damageTypes)
    {
        writer.WriteUInt32(checked((uint)damageTypes.Count));
        foreach (var definition in damageTypes.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteString(definition.Key);
            writer.WriteByte((byte)definition.Category);
            WriteOptionalGuid(writer, definition.Icon?.Value);
            WriteTint(writer, definition.Color);
            WriteOptionalGuid(writer, definition.HitSound?.Value);
            WriteOptionalGuid(writer, definition.HitEffect?.Value);
        }
    }

    private static void WriteRarities(SectionWriter writer, DefinitionCatalog<RarityDefinition> rarities)
    {
        writer.WriteUInt32(checked((uint)rarities.Count));
        foreach (var definition in rarities.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteString(definition.Key);
            WriteTint(writer, definition.Color);
            writer.WriteInt32(definition.SortOrder);
            WriteOptionalGuid(writer, definition.DropSound?.Value);
            writer.WriteInt32(definition.GroundLight);
        }
    }

    private static void WriteWeathers(SectionWriter writer, DefinitionCatalog<WeatherDefinition> weathers)
    {
        writer.WriteUInt32(checked((uint)weathers.Count));
        foreach (var definition in weathers.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            WriteOptionalGuid(writer, definition.Picture?.Value);
            WriteTint(writer, definition.Color);
            writer.WriteInt32(definition.Particles);
            writer.WriteInt32(definition.Width);
            writer.WriteInt32(definition.Length);
            writer.WriteInt32(definition.FallSpeed);
            writer.WriteInt32(definition.Wind);
            writer.WriteInt32(definition.Sway);
            writer.WriteBool(definition.Splashes);
            writer.WriteInt32(definition.Darkness);
            WriteOptionalGuid(writer, definition.FogPicture?.Value);
            writer.WriteInt32(definition.FogOpacity);
            writer.WriteInt32(definition.LightningPerMinute);
            WriteOptionalGuid(writer, definition.Sound?.Value);
            WriteOptionalGuid(writer, definition.Thunder?.Value);
        }
    }

    private static void WriteVariables(SectionWriter writer, DefinitionCatalog<VariableDefinition> variables)
    {
        writer.WriteUInt32(checked((uint)variables.Count));
        foreach (var definition in variables.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteString(definition.Key);
            writer.WriteBool(definition.Folder is not null);
            if (definition.Folder is { } folder)
            {
                writer.WriteString(folder);
            }

            writer.WriteByte((byte)definition.Kind);
            writer.WriteByte((byte)definition.Scope);
            writer.WriteByte((byte)definition.Lifetime);
            writer.WriteBool(definition.DefaultSwitch);
            writer.WriteUInt64(unchecked((ulong)definition.DefaultNumber));
            writer.WriteString(definition.DefaultText);
            writer.WriteBool(definition.MinValue.HasValue);
            if (definition.MinValue.HasValue)
            {
                writer.WriteUInt64(unchecked((ulong)definition.MinValue.Value));
            }

            writer.WriteBool(definition.MaxValue.HasValue);
            if (definition.MaxValue.HasValue)
            {
                writer.WriteUInt64(unchecked((ulong)definition.MaxValue.Value));
            }

            writer.WriteBool(definition.ClientVisible);
            writer.WriteBool(definition.TrackLeaderboard);
        }
    }

    private static void WriteStatuses(
        SectionWriter writer,
        DefinitionCatalog<StatusDefinition> statuses,
        EffectRegistry registry)
    {
        writer.WriteUInt32(checked((uint)statuses.Count));
        foreach (var definition in statuses.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteString(definition.Key);
            writer.WriteGuid(definition.Icon.Value);
            writer.WriteByte((byte)definition.Polarity);
            writer.WriteByte((byte)definition.Category);
            writer.WriteByte((byte)definition.Preset);
            writer.WriteBool(definition.Tint.HasValue);
            if (definition.Tint is { } tint)
            {
                WriteTint(writer, tint);
            }

            writer.WriteInt32(definition.DurationTicks);
            writer.WriteBool(definition.CountsOffline);
            writer.WriteUInt16((ushort)definition.EndTriggers);
            writer.WriteByte((byte)definition.Stacking);
            writer.WriteInt32(definition.MaxStacks);
            writer.WriteInt32(definition.MaxDurationTicks);
            writer.WriteUInt16((ushort)definition.Restrictions);
            writer.WriteInt32(definition.MoveSpeedPercent);
            writer.WriteInt32(definition.ShieldAmount);
            writer.WriteInt32(definition.PeriodicIntervalTicks);
            writer.WriteInt32(definition.PeriodicDamage);
            WriteOptionalGuid(writer, definition.PeriodicDamageType?.Value);
            writer.WriteInt32(definition.PeriodicHeal);
            writer.WriteInt32(definition.LightRadiusTiles);
            writer.WriteString(definition.ResistStatKey);
            writer.WriteInt32(definition.ResistPerPointPerMille);
            writer.WriteBool(definition.DiminishingReturns);
            WriteModifiers(writer, definition.Modifiers);
            WriteStatModifiers(writer, definition.StatModifiers);
            WriteEffectList(writer, definition.OnStartEffects, registry);
            WriteEffectList(writer, definition.OnEndEffects, registry);
            WriteEffectList(writer, definition.OnMaxStackEffects, registry);
            WriteEffectList(writer, definition.OnHitEffects, registry);
            WriteEffectList(writer, definition.WhenHitEffects, registry);
            WriteOptionalGuid(writer, definition.Visual?.Value);
        }
    }

    private static void WriteSpells(
        SectionWriter writer,
        DefinitionCatalog<SpellDefinition> spells,
        EffectRegistry registry)
    {
        writer.WriteUInt32(checked((uint)spells.Count));
        foreach (var spell in spells.All)
        {
            WriteCommon(writer, spell.Id.Value, spell.Name, spell.Description);
            writer.WriteString(spell.Key);
            writer.WriteGuid(spell.Icon.Value);
            writer.WriteString(spell.School);
            writer.WriteByte((byte)spell.Target);
            writer.WriteInt32(spell.RangeTiles);
            writer.WriteInt32(spell.RadiusTiles);
            writer.WriteInt32(spell.MaxTargets);
            writer.WriteInt32(spell.ManaCost);
            writer.WriteInt32(spell.HealthCost);
            WriteOptionalGuid(writer, spell.CostItem?.Value);
            writer.WriteInt32(spell.CostItemCount);
            writer.WriteInt32(spell.CastTicks);
            writer.WriteInt32(spell.CooldownTicks);
            writer.WriteString(spell.CooldownGroup);
            writer.WriteBool(spell.MoveWhileCasting);
            writer.WriteBool(spell.InterruptedByDamage);
            writer.WriteInt32(spell.LearnAtLevel);
            writer.WriteInt32(spell.ProjectileSpeed);
            writer.WriteInt32(spell.ProjectilePierce);
            writer.WriteBool(spell.ProjectileHoming);
            writer.WriteGuid(spell.ProjectileSprite.Value);
            writer.WriteGuid(spell.CastSound.Value);
            WriteOptionalGuid(writer, spell.CastingVisual?.Value);
            WriteOptionalGuid(writer, spell.CastVisual?.Value);
            WriteOptionalGuid(writer, spell.ProjectileVisual?.Value);
            WriteOptionalGuid(writer, spell.ImpactVisual?.Value);
            writer.WriteUInt32(checked((uint)spell.Classes.Length));
            foreach (var classId in spell.Classes)
            {
                writer.WriteGuid(classId.Value);
            }

            WriteEffectList(writer, spell.Effects, registry);
            WriteEffectList(writer, spell.CasterEffects, registry);
            writer.WriteString(ConditionJson.SerializeList(spell.Conditions));
        }
    }

    private static void WriteEffectList(SectionWriter writer, ImmutableArray<Effect> effects, EffectRegistry registry)
    {
        writer.WriteUInt32(checked((uint)effects.Length));
        foreach (var effect in effects)
        {
            WriteEffect(writer, effect, registry);
        }
    }

    private static void WriteTint(SectionWriter writer, LookTint tint)
    {
        writer.WriteByte(tint.R);
        writer.WriteByte(tint.G);
        writer.WriteByte(tint.B);
        writer.WriteByte(tint.A);
    }

    private static void WriteModifiers(SectionWriter writer, ImmutableArray<AttributeModifier> modifiers)
    {
        writer.WriteUInt32(checked((uint)modifiers.Length));
        foreach (var modifier in modifiers)
        {
            writer.WriteByte((byte)modifier.Kind);
            writer.WriteInt32(modifier.Amount);
            writer.WriteByte(ModifierFlags(modifier.Percent, modifier.PerLevel));
        }
    }

    private static void WriteStatModifiers(SectionWriter writer, ImmutableArray<StatModifier> modifiers)
    {
        writer.WriteUInt32(checked((uint)modifiers.Length));
        foreach (var modifier in modifiers)
        {
            writer.WriteString(modifier.StatKey);
            writer.WriteInt32(modifier.Amount);
            writer.WriteByte(ModifierFlags(modifier.Percent, modifier.PerLevel));
        }
    }

    private static byte ModifierFlags(bool percent, bool perLevel) =>
        (byte)((percent ? 1 : 0) | (perLevel ? 2 : 0));

    private static void WriteResistances(SectionWriter writer, ImmutableArray<DamageResistance> resistances)
    {
        writer.WriteUInt32(checked((uint)resistances.Length));
        foreach (var resistance in resistances)
        {
            writer.WriteGuid(resistance.Type.Value);
            writer.WriteInt32(resistance.PerMille);
        }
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

    private static void WriteDialogues(SectionWriter writer, DefinitionCatalog<DialogueDefinition> dialogues, EffectRegistry registry)
    {
        writer.WriteUInt32(checked((uint)dialogues.Count));
        foreach (var definition in dialogues.All)
        {
            writer.WriteGuid(definition.Id.Value);
            writer.WriteUInt32(checked((uint)definition.Nodes.Length));
            foreach (var node in definition.Nodes)
            {
                writer.WriteString(node.Key);
                writer.WriteString(node.Text.Value);
                WriteCondition(writer, node.When);
                writer.WriteString(ConditionJson.SerializeList(node.Conditions));
                writer.WriteUInt32(checked((uint)node.Choices.Length));
                foreach (var choice in node.Choices)
                {
                    writer.WriteString(choice.Text.Value);
                    WriteCondition(writer, choice.When);
                    writer.WriteString(ConditionJson.SerializeList(choice.Conditions));
                    writer.WriteUInt32(checked((uint)choice.Effects.Length));
                    foreach (var effect in choice.Effects)
                    {
                        WriteEffect(writer, effect, registry);
                    }

                    writer.WriteBool(choice.Next is not null);
                    writer.WriteString(choice.Next ?? string.Empty);
                    writer.WriteBool(choice.OpensShop);
                    WriteOptionalGuid(writer, choice.StartsQuest?.Value);
                    WriteOptionalGuid(writer, choice.FinishesQuest?.Value);
                    writer.WriteString(choice.LockedText.IsEmpty ? string.Empty : choice.LockedText.Value);
                }
            }
        }
    }

    private static void WriteCondition(SectionWriter writer, DialogueCondition condition)
    {
        WriteOptionalGuid(writer, condition.Quest?.Value);
        writer.WriteByte((byte)condition.Is);
        writer.WriteInt32(condition.MinLevel);
    }

    private static void WriteQuests(SectionWriter writer, DefinitionCatalog<QuestDefinition> quests)
    {
        writer.WriteUInt32(checked((uint)quests.Count));
        foreach (var definition in quests.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteInt32(definition.MinLevel);
            WriteOptionalGuid(writer, definition.Requires?.Value);
            writer.WriteByte((byte)definition.Repeat);
            writer.WriteUInt32(checked((uint)definition.Objectives.Length));
            foreach (var objective in definition.Objectives)
            {
                WriteOptionalGuid(writer, objective.Kill?.Value);
                WriteOptionalGuid(writer, objective.Item?.Value);
                writer.WriteInt32(objective.Count);
                WriteOptionalGuid(writer, objective.Talk?.Value);
                WriteOptionalGuid(writer, objective.Reach?.Value);
                writer.WriteString(objective.Variable ?? string.Empty);
                writer.WriteString(objective.Label.IsEmpty ? string.Empty : objective.Label.Value);
            }

            writer.WriteInt32(definition.Experience);
            writer.WriteUInt32(checked((uint)definition.Rewards.Length));
            foreach (var reward in definition.Rewards)
            {
                writer.WriteGuid(reward.Item.Value);
                writer.WriteInt32(reward.Amount);
            }

            writer.WriteString(ConditionJson.SerializeList(definition.StartConditions));
            writer.WriteString(ConditionJson.SerializeList(definition.CompleteConditions));
        }
    }

    private static void WriteEvents(
        SectionWriter writer,
        DefinitionCatalog<EventDefinition> events,
        EffectRegistry registry)
    {
        writer.WriteUInt32(checked((uint)events.Count));
        foreach (var definition in events.All)
        {
            WriteCommon(writer, definition.Id.Value, definition.Name, definition.Description);
            writer.WriteBool(definition.OneAtATime);
            writer.WriteUInt32(checked((uint)definition.Pages.Length));
            foreach (var page in definition.Pages)
            {
                writer.WriteString(ConditionJson.SerializeList(page.Conditions));
                writer.WriteByte((byte)page.Trigger);
                writer.WriteString(page.About);
                writer.WriteString(page.Help.Value ?? string.Empty);
                writer.WriteUInt32((uint)page.Values.Length);
                foreach (var value in page.Values)
                {
                    writer.WriteString(value);
                }

                writer.WriteInt32(page.CooldownSeconds);
                writer.WriteGuid(page.Picture.Value);
                writer.WriteBool(page.Blocks);
                writer.WriteBool(page.HoldsPlayer);
                writer.WriteByte((byte)page.Layer);
                WriteCommands(writer, page.Commands, registry);
            }
        }
    }

    private static void WriteCommands(
        SectionWriter writer,
        ImmutableArray<EventCommand> commands,
        EffectRegistry registry)
    {
        writer.WriteUInt32(checked((uint)commands.Length));
        foreach (var command in commands)
        {
            switch (command)
            {
                case EffectsCommand effects:
                    writer.WriteByte(1);
                    WriteEffectList(writer, effects.Effects, registry);
                    break;
                case SayCommand say:
                    writer.WriteByte(2);
                    writer.WriteString(say.Text.Value);
                    break;
                case ChoicesCommand question:
                    writer.WriteByte(3);
                    writer.WriteString(question.Text.Value);
                    writer.WriteUInt32(checked((uint)question.Choices.Length));
                    foreach (var choice in question.Choices)
                    {
                        writer.WriteString(choice.Text.Value);
                        writer.WriteString(ConditionJson.SerializeList(choice.Conditions));
                        WriteCommands(writer, choice.Commands, registry);
                    }

                    break;
                case IfCommand branch:
                    writer.WriteByte(4);
                    writer.WriteString(ConditionJson.SerializeList(branch.Conditions));
                    WriteCommands(writer, branch.Then, registry);
                    WriteCommands(writer, branch.Else, registry);
                    break;
                case WaitCommand wait:
                    writer.WriteByte(5);
                    writer.WriteInt32(wait.Ticks);
                    break;
                case EndCommand:
                    writer.WriteByte(6);
                    break;
                case RepeatCommand loop:
                    writer.WriteByte(7);
                    WriteCommands(writer, loop.Commands, registry);
                    break;
                case CallCommand call:
                    writer.WriteByte(11);
                    writer.WriteGuid(call.Event.Value);
                    break;
                case BreakCommand:
                    writer.WriteByte(8);
                    break;
                case NoticeCommand notice:
                    writer.WriteByte(9);
                    writer.WriteString(notice.Text.Value);
                    break;
                case SpawnNpcCommand spawn:
                    writer.WriteByte(17);
                    writer.WriteGuid(spawn.Npc.Value);
                    writer.WriteInt32(spawn.Count);
                    break;
                case RemoveNpcCommand remove:
                    writer.WriteByte(18);
                    writer.WriteGuid(remove.Npc.Value);
                    break;
                case HideNpcCommand hide:
                    writer.WriteByte(19);
                    writer.WriteGuid(hide.Npc.Value);
                    writer.WriteBool(hide.Hidden);
                    break;
                case LookCommand look:
                    writer.WriteByte(20);
                    writer.WriteGuid(look.Look.Value);
                    break;
                case TitleCommand title:
                    writer.WriteByte(21);
                    writer.WriteString(title.Title.Value ?? string.Empty);
                    break;
                case NameColorCommand name:
                    writer.WriteByte(22);
                    writer.WriteBool(name.Color is not null);
                    var tint = name.Color ?? LookTint.White;
                    writer.WriteByte(tint.R);
                    writer.WriteByte(tint.G);
                    writer.WriteByte(tint.B);
                    break;
                case QuestCommand quest:
                    writer.WriteByte(23);
                    writer.WriteGuid(quest.Quest.Value);
                    writer.WriteBool(quest.Finish);
                    break;
                case MusicCommand music:
                    writer.WriteByte(15);
                    writer.WriteGuid(music.Music.Value);
                    break;
                case VisualCommand visual:
                    writer.WriteByte(16);
                    writer.WriteGuid(visual.Visual.Value);
                    writer.WriteBool(visual.AtEvent);
                    writer.WriteGuid(visual.Npc.Value);
                    break;
                case SoundCommand sound:
                    writer.WriteByte(10);
                    writer.WriteGuid(sound.Sound.Value);
                    break;
                case ShopCommand shop:
                    writer.WriteByte(12);
                    writer.WriteGuid(shop.Shop.Value);
                    break;
                case WalkCommand walk:
                    writer.WriteByte(13);
                    writer.WriteGuid(walk.Npc.Value);
                    writer.WriteByte((byte)walk.Direction);
                    writer.WriteInt32(walk.Tiles);
                    break;
                case FaceCommand face:
                    writer.WriteByte(14);
                    writer.WriteGuid(face.Npc.Value);
                    writer.WriteByte((byte)face.Direction);
                    break;
                default:
                    throw new InvalidOperationException($"The event command {command.GetType().Name} cannot be written.");
            }
        }
    }

    private static void WriteEffect(SectionWriter writer, Effect effect, EffectRegistry registry)
    {
        if (!registry.TryGetName(effect.GetType(), out var typeName))
        {
            throw new InvalidOperationException(
                FormattableString.Invariant(
                    $"The effect type {effect.GetType().Name} is not registered and cannot be written to a bundle."));
        }

        writer.WriteString(typeName);

        switch (effect)
        {
            case DamageEffect damage:
                writer.WriteInt32(damage.Amount);
                WriteOptionalGuid(writer, damage.DamageType?.Value);
                break;

            case HealEffect heal:
                writer.WriteInt32(heal.Amount);
                break;

            case ChangeVitalEffect change:
                writer.WriteByte((byte)change.Vital);
                writer.WriteInt32(change.Amount);
                break;

            case GiveItemEffect give:
                writer.WriteGuid(give.Item.Value);
                writer.WriteInt32(give.Amount);
                break;

            case TakeItemEffect take:
                writer.WriteGuid(take.Item.Value);
                writer.WriteInt32(take.Amount);
                break;

            case GiveExperienceEffect experience:
                writer.WriteUInt64(checked((ulong)experience.Amount));
                break;

            case WarpEffect warp:
                writer.WriteGuid(warp.Map.Value);
                writer.WriteInt32(warp.Position.X);
                writer.WriteInt32(warp.Position.Y);
                break;

            case SetRespawnEffect respawn:
                writer.WriteGuid(respawn.Map.Value);
                writer.WriteInt32(respawn.Position.X);
                writer.WriteInt32(respawn.Position.Y);
                break;

            case ApplyStatusEffect apply:
                writer.WriteString(apply.Status);
                writer.WriteInt32(apply.DurationTicks);
                break;

            case RemoveStatusEffect remove:
                writer.WriteString(remove.Status);
                writer.WriteByte((byte)remove.Category);
                break;

            case LearnSpellEffect learn:
                writer.WriteString(learn.Spell);
                break;

            case DashEffect dash:
                writer.WriteInt32(dash.Tiles);
                break;

            case SetVariableEffect setVar:
                writer.WriteString(setVar.Key);
                writer.WriteByte((byte)setVar.Scope);
                writer.WriteByte((byte)setVar.Operation);
                writer.WriteUInt64(unchecked((ulong)setVar.Value));
                writer.WriteUInt64(unchecked((ulong)setVar.MaxValue));
                break;

            case FullRestoreEffect:
                break;

            case DrainEffect drain:
                writer.WriteInt32(drain.Amount);
                writer.WriteInt32(drain.HealPercent);
                break;

            case ReviveEffect revive:
                writer.WriteInt32(revive.HpPercent);
                break;

            case GiveStatPointsEffect statPoints:
                writer.WriteInt32(statPoints.Amount);
                break;

            case ChangeClassEffect changeClass:
                writer.WriteGuid(changeClass.ClassId.Value);
                break;

            case PlayVisualEffect visual:
                writer.WriteGuid(visual.Visual.Value);
                break;

            case ResetStatsEffect:
                break;

            default:
                if (!registry.TryGetCodec(effect.GetType(), out var codec))
                {
                    throw new InvalidOperationException(
                        FormattableString.Invariant(
                            $"The effect type {effect.GetType().Name} has no bundle writer."));
                }

                WriteEffectFields(writer, codec.WriteFields(effect));
                break;
        }

        writer.WriteByte((byte)effect.Target);
        writer.WriteInt32(effect.AreaRadiusTiles);
        writer.WriteInt32(effect.ChancePercent);
        writer.WriteBool(effect.AmountFormula is not null);
        if (effect.AmountFormula is { } formula)
        {
            writer.WriteString(formula);
        }

        writer.WriteString(ConditionJson.SerializeList(effect.Conditions));
        writer.WriteInt32(effect.DelayTicks);
        writer.WriteInt32(effect.RepeatCount);
        writer.WriteInt32(effect.RepeatIntervalTicks);
    }

    private static void WriteEffectFields(SectionWriter writer, EffectFields fields)
    {
        writer.WriteUInt32(checked((uint)fields.Count));
        foreach (var field in fields.Items)
        {
            writer.WriteString(field.Name);
            writer.WriteByte((byte)field.Value.Kind);
            switch (field.Value.Kind)
            {
                case EffectFieldKind.Integer:
                    writer.WriteUInt64(unchecked((ulong)field.Value.Number));
                    break;

                case EffectFieldKind.Boolean:
                    writer.WriteBool(field.Value.Boolean);
                    break;

                case EffectFieldKind.Text:
                    writer.WriteString(field.Value.Text!);
                    break;

                case EffectFieldKind.Guid:
                    writer.WriteGuid(field.Value.Identity);
                    break;

                default:
                    throw new InvalidOperationException(
                        FormattableString.Invariant($"The effect field kind '{field.Value.Kind}' has no writer."));
            }
        }
    }

    private static void WriteLooks(SectionWriter writer, ImmutableArray<LookDefinition> looks)
    {
        writer.WriteUInt32(checked((uint)looks.Length));
        foreach (var look in looks)
        {
            WriteCommon(writer, look.Id.Value, look.Name, look.Description);
            WriteLookLayers(writer, look.Layers);
        }
    }

    private static void WriteWeapon(SectionWriter writer, WeaponProfile? weapon)
    {
        writer.WriteBool(weapon is not null);
        if (weapon is null)
        {
            return;
        }

        writer.WriteByte((byte)weapon.Shape);
        writer.WriteInt32(weapon.RangeTiles);
        writer.WriteInt32(weapon.AttackTicks);
        writer.WriteInt32(weapon.MaxTargets);
        writer.WriteInt32(weapon.DamagePercent);
        writer.WriteInt32(weapon.ProjectileSpeed);
        writer.WriteGuid(weapon.ProjectileSprite.Value);
        writer.WriteGuid(weapon.SwingSound.Value);
        WriteOptionalGuid(writer, weapon.SwingVisual?.Value);
        WriteOptionalGuid(writer, weapon.ProjectileVisual?.Value);
        WriteOptionalGuid(writer, weapon.ImpactVisual?.Value);
    }

    private static void WriteItemAppearance(SectionWriter writer, ItemAppearance? appearance)
    {
        writer.WriteBool(appearance is not null);
        if (appearance is null)
        {
            return;
        }

        WriteLookLayers(writer, appearance.AddLayers);
        writer.WriteUInt32(checked((uint)appearance.HideRoles.Length));
        foreach (var role in appearance.HideRoles)
        {
            writer.WriteByte((byte)role);
        }
    }

    private static void WriteLookLayers(SectionWriter writer, ImmutableArray<LookLayer> layers)
    {
        writer.WriteUInt32(checked((uint)layers.Length));
        foreach (var layer in layers)
        {
            writer.WriteByte((byte)layer.Role);
            writer.WriteGuid(layer.Sheet.Value);
            writer.WriteBool(layer.Tint is not null);
            if (layer.Tint is { } tint)
            {
                writer.WriteByte(tint.R);
                writer.WriteByte(tint.G);
                writer.WriteByte(tint.B);
                writer.WriteByte(tint.A);
            }

            writer.WriteInt32(layer.Order);
            writer.WriteUInt32(checked((uint)layer.DirectionOrder.Length));
            foreach (var order in layer.DirectionOrder)
            {
                writer.WriteInt32(order);
            }

            writer.WriteByte((byte)layer.HeldAt);
        }
    }

    private static void WriteCommon(
        SectionWriter writer,
        Guid id,
        LocalizationKey name,
        LocalizationKey? description)
    {
        writer.WriteGuid(id);
        writer.WriteString(name.Value);
        WriteOptionalString(writer, description);
    }

    private static void WriteOptionalString(SectionWriter writer, LocalizationKey? value)
    {
        if (value is { } key && !key.IsEmpty)
        {
            writer.WriteBool(true);
            writer.WriteString(key.Value);
        }
        else
        {
            writer.WriteBool(false);
        }
    }

    private static void WriteOptionalGuid(SectionWriter writer, Guid? value)
    {
        writer.WriteBool(value is not null);
        writer.WriteGuid(value ?? Guid.Empty);
    }

    private static void WriteStats(SectionWriter writer, StatBlock stats)
    {
        writer.WriteInt32(stats.Strength);
        writer.WriteInt32(stats.Endurance);
        writer.WriteInt32(stats.Intelligence);
        writer.WriteInt32(stats.Agility);
        writer.WriteInt32(stats.Will);
    }

    private static void WriteVitals(SectionWriter writer, Vitals vitals)
    {
        writer.WriteInt32(vitals.Hp);
        writer.WriteInt32(vitals.Mp);
        writer.WriteInt32(vitals.MaxHp);
        writer.WriteInt32(vitals.MaxMp);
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
