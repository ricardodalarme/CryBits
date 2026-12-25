using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>Writes definitions in the shape the content compiler reads, with a fixed property order.</summary>
internal static class DefinitionJson
{
    /// <summary>Every definition of a set, keyed by document list name and identity.</summary>
    /// <param name="set">The definition set to write.</param>
    /// <param name="effects">
    /// The effect registry that knows custom effect names and codecs, or <see langword="null"/> for
    /// <see cref="EffectRegistry.BuiltIn"/>.
    /// </param>
    internal static Dictionary<(string List, Guid Id), JsonObject> All(
        DefinitionSet set,
        EffectRegistry? effects = null)
    {
        var registry = effects ?? EffectRegistry.BuiltIn;
        var all = new Dictionary<(string, Guid), JsonObject>();
        foreach (var value in set.Classes.Items)
        {
            all.Add(("classes", value.Id.Value), Write(value, registry));
        }

        foreach (var value in set.Items.Items)
        {
            all.Add(("items", value.Id.Value), Write(value, registry));
        }

        foreach (var value in set.Npcs.Items)
        {
            all.Add(("npcs", value.Id.Value), Write(value));
        }

        foreach (var value in set.Shops.Items)
        {
            all.Add(("shops", value.Id.Value), Write(value));
        }

        foreach (var value in set.Tilesets.Items)
        {
            all.Add(("tilesets", value.Id.Value), Write(value));
        }

        foreach (var value in set.Get<DialogueDefinition>().Items)
        {
            all.Add(("dialogues", value.Id.Value), Write(value, registry));
        }

        foreach (var value in set.Get<QuestDefinition>().Items)
        {
            all.Add(("quests", value.Id.Value), Write(value));
        }

        foreach (var value in set.Stats.Items)
        {
            all.Add(("stats", value.Id.Value), Write(value));
        }

        foreach (var value in set.Vitals.Items)
        {
            all.Add(("vitals", value.Id.Value), Write(value));
        }

        foreach (var value in set.EquipmentSlots.Items)
        {
            all.Add(("equipmentSlots", value.Id.Value), Write(value));
        }

        foreach (var value in set.ItemCategories.Items)
        {
            all.Add(("itemCategories", value.Id.Value), Write(value));
        }

        foreach (var value in set.DamageTypes.Items)
        {
            all.Add(("damageTypes", value.Id.Value), Write(value));
        }

        foreach (var value in set.Rarities.Items)
        {
            all.Add(("rarities", value.Id.Value), Write(value));
        }

        foreach (var value in set.Weathers.Items)
        {
            all.Add(("weathers", value.Id.Value), Write(value));
        }

        foreach (var value in set.Variables.Items)
        {
            all.Add(("variables", value.Id.Value), Write(value));
        }

        foreach (var value in set.Statuses.Items)
        {
            all.Add(("statuses", value.Id.Value), Write(value, registry));
        }

        foreach (var value in set.Events.Items)
        {
            all.Add(("events", value.Id.Value), Write(value, registry));
        }

        foreach (var value in set.VisualEffects.Items)
        {
            all.Add(("visualEffects", value.Id.Value), Write(value));
        }

        foreach (var value in set.Spells.Items)
        {
            all.Add(("spells", value.Id.Value), Write(value, registry));
        }

        foreach (var value in set.LootTables.Items)
        {
            all.Add(("lootTables", value.Id.Value), Write(value));
        }

        return all;
    }

    /// <summary>Writes one definition in the authoring JSON shape.</summary>
    /// <param name="definition">The typed definition to write.</param>
    /// <param name="effects">The effect registry used for custom effects, or <see langword="null"/> for built-ins.</param>
    /// <returns>The authoring JSON object.</returns>
    internal static JsonObject WriteOne(object definition, EffectRegistry? effects = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var registry = effects ?? EffectRegistry.BuiltIn;
        return definition switch
        {
            ClassDefinition value => Write(value, registry),
            ItemDefinition value => Write(value, registry),
            NpcDefinition value => Write(value),
            ShopDefinition value => Write(value),
            TilesetDefinition value => Write(value),
            DialogueDefinition value => Write(value, registry),
            QuestDefinition value => Write(value),
            StatDefinition value => Write(value),
            VitalDefinition value => Write(value),
            EquipmentSlotDefinition value => Write(value),
            ItemCategoryDefinition value => Write(value),
            DamageTypeDefinition value => Write(value),
            RarityDefinition value => Write(value),
            WeatherDefinition value => Write(value),
            VariableDefinition value => Write(value),
            StatusDefinition value => Write(value, registry),
            SpellDefinition value => Write(value, registry),
            LootTableDefinition value => Write(value),
            EventDefinition value => Write(value, registry),
            VisualEffectDefinition value => Write(value),
            _ => throw new ArgumentException(
                FormattableString.Invariant($"The definition type '{definition.GetType().Name}' has no authoring JSON writer."),
                nameof(definition)),
        };
    }

    private static JsonObject Head(Guid id, string name, string? description)
    {
        var json = new JsonObject { ["id"] = id.ToString("D"), ["name"] = name };
        Optional(json, "description", description);
        return json;
    }

    private static JsonObject Write(ClassDefinition value, EffectRegistry registry)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["sprite"] = value.Sprite.Value.ToString("D");
        Optional(json, "femaleSprite", value.FemaleSprite?.Value.ToString("D"));
        json["allowedGenders"] = Name(value.AllowedGenders);
        json["baseStats"] = new JsonObject
        {
            ["strength"] = value.BaseStats.Strength,
            ["endurance"] = value.BaseStats.Endurance,
            ["intelligence"] = value.BaseStats.Intelligence,
            ["agility"] = value.BaseStats.Agility,
            ["will"] = value.BaseStats.Will,
        };
        json["baseVitals"] = new JsonObject
        {
            ["hp"] = value.BaseVitals.Hp,
            ["mp"] = value.BaseVitals.Mp,
            ["maxHp"] = value.BaseVitals.MaxHp,
            ["maxMp"] = value.BaseVitals.MaxMp,
        };
        json["startingItems"] = Array(value.StartingItems, static stack => new JsonObject
        {
            ["item"] = stack.Item.Value.ToString("D"),
            ["amount"] = stack.Amount,
        });
        json["startMap"] = value.StartMap.Value.ToString("D");
        json["startPosition"] = new JsonObject { ["x"] = value.StartPosition.X, ["y"] = value.StartPosition.Y };
        json["startDirection"] = Name(value.StartDirection);
        if (!value.Looks.IsDefaultOrEmpty)
        {
            json["looks"] = Array(value.Looks, WriteLook);
        }

        if (!value.Resistances.IsDefaultOrEmpty)
        {
            json["resistances"] = WriteResistances(value.Resistances);
        }

        if (!value.Modifiers.IsDefaultOrEmpty)
        {
            json["modifiers"] = WriteModifiers(value.Modifiers);
        }

        if (!value.StatModifiers.IsDefaultOrEmpty)
        {
            json["statModifiers"] = WriteStatModifiers(value.StatModifiers);
        }

        if (value.Locked)
        {
            json["locked"] = true;
        }

        Optional(json, "parentClass", value.ParentClass?.Value.ToString("D"));
        if (value.RequiredLevel != 0)
        {
            json["requiredLevel"] = value.RequiredLevel;
        }

        if (!value.KeepLevelOnChange)
        {
            json["keepLevelOnChange"] = false;
        }

        if (value.ResetStatsOnChange)
        {
            json["resetStatsOnChange"] = true;
        }

        if (value.StatPointsPerLevel is { } points)
        {
            json["statPointsPerLevel"] = points;
        }

        Optional(json, "experienceFormula", value.ExperienceFormula);
        if (!value.ExperienceTable.IsDefaultOrEmpty)
        {
            json["experienceTable"] = new JsonArray([.. value.ExperienceTable.Select(static xp => (JsonNode)JsonValue.Create(xp))]);
        }

        if (!value.LevelRewards.IsDefaultOrEmpty)
        {
            json["levelRewards"] = Array(value.LevelRewards, reward =>
            {
                var entry = new JsonObject { ["level"] = reward.Level };
                if (reward.StatPoints != 0)
                {
                    entry["statPoints"] = reward.StatPoints;
                }

                if (!reward.Effects.IsDefaultOrEmpty)
                {
                    entry["effects"] = new JsonArray([.. reward.Effects.Select(effect => (JsonNode)WriteEffect(effect, registry))]);
                }

                return entry;
            });
        }

        return json;
    }

    private static JsonObject WriteLook(LookDefinition look)
    {
        var json = Head(look.Id.Value, look.Name.Value, look.Description?.Value);
        json["layers"] = Array(look.Layers, WriteLookLayer);
        return json;
    }

    private static JsonObject WriteLookLayer(LookLayer layer)
    {
        var json = new JsonObject
        {
            ["role"] = Name(layer.Role),
            ["sheet"] = layer.Sheet.Value.ToString("D"),
        };
        if (layer.Tint is { } tint)
        {
            json["tint"] = new JsonObject
            {
                ["r"] = tint.R,
                ["g"] = tint.G,
                ["b"] = tint.B,
                ["a"] = tint.A,
            };
        }

        json["order"] = layer.Order;
        if (!layer.DirectionOrder.IsDefaultOrEmpty)
        {
            json["directionOrder"] = Array(layer.DirectionOrder, static order => JsonValue.Create(order));
        }

        if (layer.HeldAt != AnchorPoint.None)
        {
            json["heldAt"] = Name(layer.HeldAt);
        }

        return json;
    }

    private static JsonObject Write(ItemDefinition value, EffectRegistry registry)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["icon"] = value.Icon.Value.ToString("D");
        json["kind"] = Name(value.Kind);
        json["stackable"] = value.Stackable;
        json["maxStack"] = value.MaxStack;
        Optional(json, "equipSlot", value.EquipSlot is { } slot ? Name(slot) : null);
        Optional(json, "equipSlotId", value.EquipSlotId?.Value.ToString("D"));
        Optional(json, "category", value.Category?.Value.ToString("D"));
        Optional(json, "rarity", value.Rarity?.Value.ToString("D"));
        Optional(json, "damageType", value.DamageType?.Value.ToString("D"));
        Optional(json, "requiredClass", value.RequiredClass?.Value.ToString("D"));
        json["price"] = value.Price;
        json["potionExperience"] = value.PotionExperience;
        json["modifiers"] = WriteModifiers(value.Modifiers);
        if (!value.StatModifiers.IsDefaultOrEmpty)
        {
            json["statModifiers"] = WriteStatModifiers(value.StatModifiers);
        }

        if (!value.Resistances.IsDefaultOrEmpty)
        {
            json["resistances"] = WriteResistances(value.Resistances);
        }

        json["effects"] = Array(value.Effects, effect => WriteEffect(effect, registry));
        if (!value.UseConditions.IsDefaultOrEmpty)
        {
            json["useConditions"] = ConditionJson.WriteArray(value.UseConditions);
        }
        if (value.Weapon is { } weapon)
        {
            json["weapon"] = WriteProfile(weapon);
        }

        if (value.Appearance is { } appearance)
        {
            json["appearance"] = new JsonObject
            {
                ["addLayers"] = Array(appearance.AddLayers, WriteLookLayer),
                ["hideRoles"] = Array(appearance.HideRoles, static role => JsonValue.Create(Name(role))),
            };
        }

        return json;
    }

    private static JsonObject WriteDamageEffect(DamageEffect damage)
    {
        var json = new JsonObject { ["type"] = EffectTypes.Damage, ["amount"] = damage.Amount };
        Optional(json, "damageType", damage.DamageType?.Value.ToString("D"));
        return json;
    }

    private static JsonObject WriteEffect(Effect effect, EffectRegistry registry)
    {
        var json = effect switch
        {
            DamageEffect damage => WriteDamageEffect(damage),
            HealEffect heal => new JsonObject { ["type"] = EffectTypes.Heal, ["amount"] = heal.Amount },
            ChangeVitalEffect change => new JsonObject
            {
                ["type"] = EffectTypes.ChangeVital,
                ["vital"] = Name(change.Vital),
                ["amount"] = change.Amount,
            },
            GiveItemEffect give => new JsonObject
            {
                ["type"] = EffectTypes.GiveItem,
                ["item"] = give.Item.Value.ToString("D"),
                ["amount"] = give.Amount,
            },
            TakeItemEffect take => new JsonObject
            {
                ["type"] = EffectTypes.TakeItem,
                ["item"] = take.Item.Value.ToString("D"),
                ["amount"] = take.Amount,
            },
            GiveExperienceEffect experience => new JsonObject
            {
                ["type"] = EffectTypes.GiveExperience,
                ["amount"] = experience.Amount,
            },
            WarpEffect warp => new JsonObject
            {
                ["type"] = EffectTypes.Warp,
                ["map"] = warp.Map.Value.ToString("D"),
                ["position"] = new JsonObject { ["x"] = warp.Position.X, ["y"] = warp.Position.Y },
            },
            SetRespawnEffect respawn => new JsonObject
            {
                ["type"] = EffectTypes.SetRespawn,
                ["map"] = respawn.Map.Value.ToString("D"),
                ["position"] = new JsonObject { ["x"] = respawn.Position.X, ["y"] = respawn.Position.Y },
            },
            ApplyStatusEffect apply => new JsonObject
            {
                ["type"] = EffectTypes.ApplyStatus,
                ["status"] = apply.Status,
                ["durationTicks"] = apply.DurationTicks,
            },
            RemoveStatusEffect remove => WriteRemoveStatusEffect(remove),
            LearnSpellEffect learn => new JsonObject { ["type"] = EffectTypes.LearnSpell, ["spell"] = learn.Spell },
            DashEffect dash => new JsonObject { ["type"] = EffectTypes.Dash, ["tiles"] = dash.Tiles },
            SetVariableEffect setVar => new JsonObject
            {
                ["type"] = EffectTypes.SetVariable,
                ["key"] = setVar.Key,
                ["scope"] = setVar.Scope.ToString(),
                ["operation"] = setVar.Operation.ToString(),
                ["value"] = setVar.Value,
                ["maxValue"] = setVar.MaxValue,
            },
            FullRestoreEffect => new JsonObject { ["type"] = EffectTypes.FullRestore },
            DrainEffect drain => new JsonObject
            {
                ["type"] = EffectTypes.Drain,
                ["amount"] = drain.Amount,
                ["healPercent"] = drain.HealPercent,
            },
            ReviveEffect revive => new JsonObject
            {
                ["type"] = EffectTypes.Revive,
                ["hpPercent"] = revive.HpPercent,
            },
            ChangeClassEffect changeClass => new JsonObject
            {
                ["type"] = EffectTypes.ChangeClass,
                ["class"] = changeClass.ClassId.Value.ToString("D"),
            },
            PlayVisualEffect visual => new JsonObject
            {
                ["type"] = EffectTypes.PlayVisual,
                ["visual"] = visual.Visual.Value.ToString("D"),
            },
            ResetStatsEffect => new JsonObject { ["type"] = EffectTypes.ResetStats },
            GiveStatPointsEffect statPoints => new JsonObject
            {
                ["type"] = EffectTypes.GiveStatPoints,
                ["amount"] = statPoints.Amount,
            },
            _ => WriteCustomEffect(effect, registry),
        };

        if (effect.Target != EffectTarget.Target)
        {
            json["target"] = effect.Target.ToString();
        }

        if (effect.AreaRadiusTiles > 0)
        {
            json["areaRadiusTiles"] = effect.AreaRadiusTiles;
        }

        if (effect.ChancePercent != 100)
        {
            json["chancePercent"] = effect.ChancePercent;
        }

        if (!string.IsNullOrWhiteSpace(effect.AmountFormula))
        {
            json["amountFormula"] = effect.AmountFormula;
        }

        if (!effect.Conditions.IsDefaultOrEmpty)
        {
            json["conditions"] = ConditionJson.WriteArray(effect.Conditions);
        }

        if (effect.DelayTicks > 0)
        {
            json["delayTicks"] = effect.DelayTicks;
        }

        if (effect.RepeatCount > 0)
        {
            json["repeatCount"] = effect.RepeatCount;
        }

        if (effect.RepeatIntervalTicks > 0)
        {
            json["repeatIntervalTicks"] = effect.RepeatIntervalTicks;
        }

        return json;
    }

    private static JsonObject WriteCustomEffect(Effect effect, EffectRegistry registry)
    {
        if (!registry.TryGetName(effect.GetType(), out var typeName))
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The effect type {effect.GetType().Name} is not registered."));
        }

        if (!registry.TryGetCodec(effect.GetType(), out var codec))
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The effect type '{typeName}' has no editor JSON writer."));
        }

        var json = new JsonObject { ["type"] = typeName };
        foreach (var field in codec.WriteFields(effect).Items)
        {
            json[field.Name] = field.Value.Kind switch
            {
                EffectFieldKind.Integer => JsonValue.Create(field.Value.Number),
                EffectFieldKind.Boolean => JsonValue.Create(field.Value.Boolean),
                EffectFieldKind.Text => JsonValue.Create(field.Value.Text),
                EffectFieldKind.Guid => JsonValue.Create(field.Value.Identity.ToString("D")),
                _ => throw new InvalidOperationException(
                    FormattableString.Invariant($"The effect field kind '{field.Value.Kind}' has no editor JSON writer.")),
            };
        }

        return json;
    }

    private static JsonObject WriteProfile(WeaponProfile weapon)
    {
        var profile = new JsonObject
        {
            ["shape"] = Name(weapon.Shape),
            ["rangeTiles"] = weapon.RangeTiles,
            ["attackTicks"] = weapon.AttackTicks,
            ["maxTargets"] = weapon.MaxTargets,
            ["damagePercent"] = weapon.DamagePercent,
            ["projectileSpeed"] = weapon.ProjectileSpeed,
        };
        Optional(profile, "projectileSprite", weapon.ProjectileSprite.IsEmpty ? null : weapon.ProjectileSprite.Value.ToString("D"));
        Optional(profile, "swingSound", weapon.SwingSound.IsEmpty ? null : weapon.SwingSound.Value.ToString("D"));
        Optional(profile, "swingVisual", weapon.SwingVisual?.Value.ToString("D"));
        Optional(profile, "projectileVisual", weapon.ProjectileVisual?.Value.ToString("D"));
        Optional(profile, "impactVisual", weapon.ImpactVisual?.Value.ToString("D"));
        return profile;
    }

    private static JsonObject Write(NpcDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["sprite"] = value.Sprite.Value.ToString("D");
        json["behavior"] = Name(value.Behavior);
        json["stats"] = new JsonObject
        {
            ["strength"] = value.Stats.Strength,
            ["endurance"] = value.Stats.Endurance,
            ["intelligence"] = value.Stats.Intelligence,
            ["agility"] = value.Stats.Agility,
            ["will"] = value.Stats.Will,
        };
        json["vitals"] = new JsonObject
        {
            ["hp"] = value.Vitals.Hp,
            ["mp"] = value.Vitals.Mp,
            ["maxHp"] = value.Vitals.MaxHp,
            ["maxMp"] = value.Vitals.MaxMp,
        };
        json["aggroRangeTiles"] = value.AggroRangeTiles;
        json["movementSpeed"] = value.MovementSpeed;
        json["experienceReward"] = value.ExperienceReward;
        json["drops"] = Array(value.Drops, static drop => new JsonObject
        {
            ["item"] = drop.Item.Value.ToString("D"),
            ["chancePerMille"] = drop.ChancePerMille,
            ["minAmount"] = drop.MinAmount,
            ["maxAmount"] = drop.MaxAmount,
        });
        Optional(json, "dialogue", value.Dialogue?.Value);
        Optional(json, "conversation", value.Conversation?.Value.ToString("D"));
        Optional(json, "shop", value.Shop?.Value.ToString("D"));
        json["respawnSeconds"] = value.RespawnSeconds;
        if (value.Appears != NpcPresence.Always)
        {
            json["appears"] = Name(value.Appears);
        }

        if (value.Level != 1)
        {
            json["level"] = value.Level;
        }

        if (!value.Spells.IsDefaultOrEmpty)
        {
            json["spells"] = Array(value.Spells, static spell => JsonValue.Create(spell.Value.ToString("D")));
        }

        if (!value.Resistances.IsDefaultOrEmpty)
        {
            json["resistances"] = WriteResistances(value.Resistances);
        }

        if (!value.LootTables.IsDefaultOrEmpty)
        {
            json["lootTables"] = Array(value.LootTables, static table => JsonValue.Create(table.Value.ToString("D")));
        }

        Optional(json, "title", value.Title?.Value);
        if (value.Tint != LookTint.White)
        {
            json["tint"] = WriteColor(value.Tint);
        }

        if (value.Faction.Length > 0)
        {
            json["faction"] = value.Faction;
        }

        if (!value.Enemies.IsDefaultOrEmpty)
        {
            json["enemies"] = new JsonArray([.. value.Enemies.Select(static enemy => (JsonNode?)JsonValue.Create(enemy))]);
        }

        if (value.Unattackable)
        {
            json["unattackable"] = true;
        }

        if (value.Boss)
        {
            json["boss"] = true;
        }

        if (value.LootEveryKill)
        {
            json["lootEveryKill"] = true;
        }

        if (value.Weapon is { } weapon)
        {
            json["weapon"] = WriteProfile(weapon);
        }

        if (value.RareVersion is { } rare)
        {
            json["rareVersion"] = rare.Value.ToString("D");
        }

        if (value.RareChancePerMille != 0)
        {
            json["rareChancePerMille"] = value.RareChancePerMille;
        }

        if (value.LeashTiles != 0)
        {
            json["leashTiles"] = value.LeashTiles;
        }

        if (!value.Rules.IsEmpty)
        {
            json["rules"] = Array(value.Rules, static rule =>
            {
                var entry = new JsonObject { ["when"] = Name(rule.When), ["do"] = Name(rule.Do) };
                if (rule.Value != 0)
                {
                    entry["value"] = rule.Value;
                }

                if (rule.Amount != 0)
                {
                    entry["amount"] = rule.Amount;
                }

                if (rule.Spell is { } spell)
                {
                    entry["spell"] = spell.Value.ToString("D");
                }

                if (rule.Npc is { } helper)
                {
                    entry["npc"] = helper.Value.ToString("D");
                }

                if (!rule.Text.IsEmpty)
                {
                    entry["text"] = rule.Text.Value;
                }

                if (rule.CooldownSeconds != 0)
                {
                    entry["cooldownSeconds"] = rule.CooldownSeconds;
                }

                return entry;
            });
        }

        return json;
    }

    private static JsonObject Write(LootTableDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["rolls"] = value.Rolls;
        if (value.NoRepeats)
        {
            json["noRepeats"] = true;
        }

        json["entries"] = Array(value.Entries, static entry =>
        {
            var row = new JsonObject();
            Optional(row, "item", entry.Item?.Value.ToString("D"));
            Optional(row, "table", entry.Table?.Value.ToString("D"));
            row["weight"] = entry.Weight;
            row["chancePerMille"] = entry.ChancePerMille;
            row["minAmount"] = entry.MinAmount;
            row["maxAmount"] = entry.MaxAmount;
            if (!entry.Conditions.IsDefaultOrEmpty)
            {
                row["conditions"] = ConditionJson.WriteArray(entry.Conditions);
            }

            return row;
        });
        return json;
    }

    private static JsonObject Write(DialogueDefinition value, EffectRegistry registry)
    {
        // DialogueDefinition inherits Name and Description from the definition base, but the authored
        // dialogue schema has no such fields, so they are dropped consistently on both sides.
        var nodes = value.Nodes;
        var json = new JsonObject { ["id"] = value.Id.Value.ToString("D") };
        json["nodes"] = Array(nodes, node =>
        {
            var nodeJson = new JsonObject
            {
                ["key"] = node.Key,
                ["text"] = node.Text.Value,
            };
            OptionalCondition(nodeJson, "when", node.When);
            if (!node.Conditions.IsDefaultOrEmpty)
            {
                nodeJson["conditions"] = ConditionJson.WriteArray(node.Conditions);
            }

            nodeJson["choices"] = Array(node.Choices, choice =>
            {
                var choiceJson = new JsonObject { ["text"] = choice.Text.Value };
                OptionalCondition(choiceJson, "when", choice.When);
                if (!choice.Conditions.IsDefaultOrEmpty)
                {
                    choiceJson["conditions"] = ConditionJson.WriteArray(choice.Conditions);
                }

                if (!choice.Effects.IsDefaultOrEmpty)
                {
                    choiceJson["effects"] = Array(choice.Effects, effect => WriteEffect(effect, registry));
                }

                Optional(choiceJson, "next", choice.Next);
                if (choice.OpensShop)
                {
                    choiceJson["opensShop"] = true;
                }

                Optional(choiceJson, "startsQuest", choice.StartsQuest?.Value.ToString("D"));
                Optional(choiceJson, "finishesQuest", choice.FinishesQuest?.Value.ToString("D"));
                Optional(choiceJson, "lockedText", choice.LockedText.IsEmpty ? null : choice.LockedText.Value);
                return choiceJson;
            });
            return nodeJson;
        });
        return json;
    }

    private static JsonObject Write(QuestDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["minLevel"] = value.MinLevel;
        Optional(json, "requires", value.Requires?.Value.ToString("D"));
        if (value.Repeat != QuestRepeat.Never)
        {
            json["repeat"] = value.Repeat == QuestRepeat.Daily ? "daily" : "always";
        }

        json["objectives"] = Array(value.Objectives, static objective =>
        {
            var objectiveJson = new JsonObject();
            Optional(objectiveJson, "kill", objective.Kill?.Value.ToString("D"));
            Optional(objectiveJson, "item", objective.Item?.Value.ToString("D"));
            Optional(objectiveJson, "talk", objective.Talk?.Value.ToString("D"));
            Optional(objectiveJson, "reach", objective.Reach?.Value.ToString("D"));
            Optional(objectiveJson, "variable", objective.Variable);
            Optional(objectiveJson, "label", objective.Label.IsEmpty ? null : objective.Label.Value);
            objectiveJson["count"] = objective.Count;
            return objectiveJson;
        });
        json["experience"] = value.Experience;
        json["rewards"] = Array(value.Rewards, static reward => new JsonObject
        {
            ["item"] = reward.Item.Value.ToString("D"),
            ["amount"] = reward.Amount,
        });
        if (!value.StartConditions.IsDefaultOrEmpty)
        {
            json["startConditions"] = ConditionJson.WriteArray(value.StartConditions);
        }

        if (!value.CompleteConditions.IsDefaultOrEmpty)
        {
            json["completeConditions"] = ConditionJson.WriteArray(value.CompleteConditions);
        }

        return json;
    }

    private static void OptionalCondition(JsonObject target, string property, in DialogueCondition condition)
    {
        if (condition.Quest is null && condition.MinLevel == 0)
        {
            return;
        }

        var json = new JsonObject();
        if (condition.Quest is { } quest)
        {
            json["quest"] = quest.Value.ToString("D");
            json["is"] = Name(condition.Is);
        }

        if (condition.MinLevel != 0)
        {
            json["minLevel"] = condition.MinLevel;
        }

        target[property] = json;
    }

    private static JsonObject Write(StatDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        Optional(json, "shortName", value.ShortName?.Value);
        Optional(json, "icon", value.Icon?.Value.ToString("D"));
        json["minimum"] = value.Minimum;
        json["maximum"] = value.Maximum;
        json["startingValue"] = value.StartingValue;
        json["spendable"] = value.Spendable;
        Optional(json, "formula", value.Formula);
        json["sortOrder"] = value.SortOrder;
        return json;
    }

    private static JsonObject Write(VitalDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        Optional(json, "shortName", value.ShortName?.Value);
        Optional(json, "icon", value.Icon?.Value.ToString("D"));
        json["color"] = WriteColor(value.Color);
        json["maximum"] = value.Maximum;
        json["startingAmount"] = value.StartingAmount;
        json["atZero"] = Name(value.AtZero);
        Optional(json, "zeroEventKey", value.ZeroEventKey);
        json["combatRegen"] = WriteRegen(value.CombatRegen);
        json["restingRegen"] = WriteRegen(value.RestingRegen);
        json["movingRegen"] = WriteRegen(value.MovingRegen);
        json["decayAmount"] = value.DecayAmount;
        json["decayIntervalTicks"] = value.DecayIntervalTicks;
        json["sortOrder"] = value.SortOrder;
        return json;
    }

    private static JsonObject WriteRegen(VitalRegenRules rules) => new()
    {
        ["amount"] = rules.Amount,
        ["percentPerMille"] = rules.PercentPerMille,
        ["intervalTicks"] = rules.IntervalTicks,
    };

    private static JsonObject Write(EquipmentSlotDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        Optional(json, "shortName", value.ShortName?.Value);
        Optional(json, "icon", value.Icon?.Value.ToString("D"));
        json["position"] = value.Position;
        json["categories"] = Array(value.Categories, static category => JsonValue.Create(category.Value.ToString("D")));
        json["copies"] = value.Copies;
        json["lookRole"] = Name(value.LookRole);
        json["requiredLevel"] = value.RequiredLevel;
        Optional(json, "requiredStatKey", value.RequiredStatKey);
        json["requiredStatValue"] = value.RequiredStatValue;
        json["sortOrder"] = value.SortOrder;
        return json;
    }

    private static JsonObject Write(ItemCategoryDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        Optional(json, "icon", value.Icon?.Value.ToString("D"));
        Optional(json, "parent", value.Parent?.Value.ToString("D"));
        json["sortOrder"] = value.SortOrder;
        json["showAsFilter"] = value.ShowAsFilter;
        return json;
    }

    private static JsonObject Write(DamageTypeDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        Optional(json, "icon", value.Icon?.Value.ToString("D"));
        if (value.Category != DamageCategory.Physical)
        {
            json["category"] = Name(value.Category);
        }

        json["color"] = WriteColor(value.Color);
        Optional(json, "hitSound", value.HitSound?.Value.ToString("D"));
        Optional(json, "hitEffect", value.HitEffect?.Value.ToString("D"));
        return json;
    }

    private static JsonObject Write(RarityDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        json["color"] = WriteColor(value.Color);
        json["sortOrder"] = value.SortOrder;
        Optional(json, "dropSound", value.DropSound?.Value.ToString("D"));
        json["groundLight"] = value.GroundLight;
        return json;
    }

    private static JsonObject Write(WeatherDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        Optional(json, "picture", value.Picture?.Value.ToString("D"));
        json["color"] = WriteColor(value.Color);
        json["particles"] = value.Particles;
        json["width"] = value.Width;
        json["length"] = value.Length;
        json["fallSpeed"] = value.FallSpeed;
        json["wind"] = value.Wind;
        json["sway"] = value.Sway;
        json["splashes"] = value.Splashes;
        json["darkness"] = value.Darkness;
        Optional(json, "fogPicture", value.FogPicture?.Value.ToString("D"));
        json["fogOpacity"] = value.FogOpacity;
        json["lightningPerMinute"] = value.LightningPerMinute;
        Optional(json, "sound", value.Sound?.Value.ToString("D"));
        Optional(json, "thunder", value.Thunder?.Value.ToString("D"));
        return json;
    }

    private static JsonObject Write(VariableDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        Optional(json, "folder", value.Folder);
        json["kind"] = Name(value.Kind);
        json["scope"] = Name(value.Scope);
        json["lifetime"] = Name(value.Lifetime);
        if (value.DefaultSwitch)
        {
            json["defaultSwitch"] = true;
        }

        if (value.DefaultNumber != 0)
        {
            json["defaultNumber"] = value.DefaultNumber;
        }

        if (!string.IsNullOrEmpty(value.DefaultText))
        {
            json["defaultText"] = value.DefaultText;
        }

        if (value.MinValue.HasValue)
        {
            json["minValue"] = value.MinValue.Value;
        }

        if (value.MaxValue.HasValue)
        {
            json["maxValue"] = value.MaxValue.Value;
        }

        if (value.ClientVisible)
        {
            json["clientVisible"] = true;
        }

        if (value.TrackLeaderboard)
        {
            json["trackLeaderboard"] = true;
        }

        return json;
    }

    private static JsonObject WriteColor(LookTint color) => new()
    {
        ["r"] = color.R,
        ["g"] = color.G,
        ["b"] = color.B,
        ["a"] = color.A,
    };

    private static JsonArray WriteResistances(ImmutableArray<DamageResistance> resistances) =>
        Array(resistances, static resistance => new JsonObject
        {
            ["type"] = resistance.Type.Value.ToString("D"),
            ["perMille"] = resistance.PerMille,
        });

    private static JsonArray WriteModifiers(ImmutableArray<AttributeModifier> modifiers) =>
        Array(modifiers, static modifier =>
        {
            var json = new JsonObject
            {
                ["kind"] = Name(modifier.Kind),
                ["amount"] = modifier.Amount,
            };
            if (modifier.Percent)
            {
                json["percent"] = true;
            }

            if (modifier.PerLevel)
            {
                json["perLevel"] = true;
            }

            return json;
        });

    private static JsonArray WriteStatModifiers(ImmutableArray<StatModifier> modifiers) =>
        Array(modifiers, static modifier =>
        {
            var json = new JsonObject
            {
                ["stat"] = modifier.StatKey,
                ["amount"] = modifier.Amount,
            };
            if (modifier.Percent)
            {
                json["percent"] = true;
            }

            if (modifier.PerLevel)
            {
                json["perLevel"] = true;
            }

            return json;
        });

    private static JsonObject Write(ShopDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["items"] = Array(value.Items, static item => new JsonObject
        {
            ["item"] = item.Item.Value.ToString("D"),
            ["buyPrice"] = item.BuyPrice,
            ["sellPrice"] = item.SellPrice,
        });
        if (value.OpenHour != value.CloseHour)
        {
            json["openHour"] = value.OpenHour;
            json["closeHour"] = value.CloseHour;
        }

        if (!value.EntryConditions.IsDefaultOrEmpty)
        {
            json["entryConditions"] = ConditionJson.WriteArray(value.EntryConditions);
        }

        if (!value.BuyConditions.IsDefaultOrEmpty)
        {
            json["buyConditions"] = ConditionJson.WriteArray(value.BuyConditions);
        }

        return json;
    }

    private static JsonObject Write(TilesetDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["texture"] = value.Texture.Value.ToString("D");
        json["tileWidth"] = value.TileWidth;
        json["tileHeight"] = value.TileHeight;
        json["tiles"] = Array(value.Tiles, static tile => new JsonObject
        {
            ["index"] = tile.Index,
            ["sourceX"] = tile.SourceX,
            ["sourceY"] = tile.SourceY,
            ["width"] = tile.Width,
            ["height"] = tile.Height,
            ["blocked"] = tile.Blocked,
            ["flags"] = Array(
                Enum.GetValues<TileFlags>().Where(flag => flag != TileFlags.None && tile.Flags.HasFlag(flag)),
                static flag => JsonValue.Create(Name(flag))),
        });
        if (!value.Autotiles.IsDefaultOrEmpty)
        {
            json["autotiles"] = Array(value.Autotiles, static autotile => new JsonObject
            {
                ["name"] = autotile.Name,
                ["layout"] = Name(autotile.Layout),
                ["tiles"] = Array(autotile.Tiles, static index => JsonValue.Create(index)),
            });
        }

        return json;
    }

    private static JsonObject WriteRemoveStatusEffect(RemoveStatusEffect remove)
    {
        var obj = new JsonObject
        {
            ["type"] = EffectTypes.RemoveStatus,
            ["status"] = remove.Status,
        };
        if (remove.Category != StatusCategory.None)
        {
            obj["category"] = Name(remove.Category);
        }

        return obj;
    }

    private static void Look(JsonObject row, bool additive, VisualEffectDepth depth, bool glows)
    {
        if (additive)
        {
            row["additive"] = true;
        }

        if (depth != VisualEffectDepth.Front)
        {
            row["depth"] = Name(depth);
        }

        if (glows)
        {
            row["glowsInDark"] = true;
        }
    }

    private static JsonObject Write(VisualEffectDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["particles"] = Array(value.Particles, static group =>
        {
            var row = new JsonObject();
            Optional(row, "picture", group.Picture?.Value.ToString("D"));
            row["anchor"] = Name(group.Anchor);
            row["offsetX"] = group.OffsetX;
            row["offsetY"] = group.OffsetY;
            row["startMs"] = group.StartMs;
            row["emitMs"] = group.EmitMs;
            row["count"] = group.Count;
            row["lifeMs"] = group.LifeMs;
            row["areaRadius"] = group.AreaRadius;
            row["direction"] = group.Direction;
            row["spread"] = group.Spread;
            row["speed"] = group.Speed;
            row["gravity"] = group.Gravity;
            row["sizeStart"] = group.SizeStart;
            row["sizeEnd"] = group.SizeEnd;
            row["colorStart"] = WriteColor(group.ColorStart);
            row["colorEnd"] = WriteColor(group.ColorEnd);
            if (group.Follows)
            {
                row["follows"] = true;
            }

            if (group.Turns)
            {
                row["turns"] = true;
            }

            Look(row, group.Additive, group.Depth, group.GlowsInDark);
            return row;
        });
        if (!value.Pictures.IsDefaultOrEmpty)
        {
            json["pictures"] = Array(value.Pictures, static picture =>
            {
                var row = new JsonObject
                {
                    ["picture"] = picture.Picture.Value.ToString("D"),
                    ["columns"] = picture.Columns,
                    ["rows"] = picture.Rows,
                    ["frameMs"] = picture.FrameMs,
                    ["startMs"] = picture.StartMs,
                    ["durationMs"] = picture.DurationMs,
                    ["anchor"] = Name(picture.Anchor),
                    ["offsetX"] = picture.OffsetX,
                    ["offsetY"] = picture.OffsetY,
                    ["scalePercent"] = picture.ScalePercent,
                    ["tint"] = WriteColor(picture.Tint),
                    ["follows"] = picture.Follows,
                };
                if (picture.Turns)
                {
                    row["turns"] = true;
                }

                Look(row, picture.Additive, picture.Depth, picture.GlowsInDark);
                return row;
            });
        }

        if (value.LightRadius != 0)
        {
            json["lightRadius"] = value.LightRadius;
            json["lightColor"] = WriteColor(value.LightColor);
            json["lightStartMs"] = value.LightStartMs;
            json["lightMs"] = value.LightMs;
            json["lightFlickers"] = value.LightFlickers;
        }

        if (value.ShakePixels != 0)
        {
            json["shakePixels"] = value.ShakePixels;
            json["shakeMs"] = value.ShakeMs;
        }

        if (value.FlashOpacity != 0)
        {
            json["flashOpacity"] = value.FlashOpacity;
            json["flashColor"] = WriteColor(value.FlashColor);
            json["flashMs"] = value.FlashMs;
        }

        if (value.Priority != VisualEffectPriority.Normal)
        {
            json["priority"] = Name(value.Priority);
        }

        if (value.Moment != VisualEffectMoment.None)
        {
            json["moment"] = Name(value.Moment);
        }

        if (value.HitStopMs != 0)
        {
            json["hitStopMs"] = value.HitStopMs;
        }

        if (value.PushPixels != 0)
        {
            json["pushPixels"] = value.PushPixels;
        }

        if (value.VictimFlashMs != 0)
        {
            json["victimFlashMs"] = value.VictimFlashMs;
        }

        Optional(json, "sound", value.Sound?.Value.ToString("D"));
        if (value.SoundDelayMs != 0)
        {
            json["soundDelayMs"] = value.SoundDelayMs;
        }

        return json;
    }

    private static JsonObject Write(EventDefinition value, EffectRegistry registry)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        if (value.OneAtATime)
        {
            json["oneAtATime"] = true;
        }

        json["pages"] = Array(value.Pages, page =>
        {
            var written = new JsonObject { ["trigger"] = Name(page.Trigger) };
            if (page.About.Length > 0)
            {
                written["about"] = page.About;
            }

            if (!page.Help.IsEmpty)
            {
                written["help"] = page.Help.Value;
            }

            if (!page.Values.IsEmpty)
            {
                written["values"] = Array(page.Values, static value => JsonValue.Create(value));
            }

            if (page.CooldownSeconds != 0)
            {
                written["cooldownSeconds"] = page.CooldownSeconds;
            }

            if (!page.Conditions.IsDefaultOrEmpty)
            {
                written["conditions"] = ConditionJson.WriteArray(page.Conditions);
            }

            if (!page.Picture.IsEmpty)
            {
                written["picture"] = page.Picture.Value.ToString("D");
            }

            if (page.Blocks)
            {
                written["blocks"] = true;
            }

            if (page.HoldsPlayer)
            {
                written["holdsPlayer"] = true;
            }

            if (page.Layer != EventLayer.Same)
            {
                written["layer"] = Name(page.Layer);
            }

            written["commands"] = WriteCommands(page.Commands, registry);
            return written;
        });
        return json;
    }

    private static JsonArray WriteCommands(ImmutableArray<EventCommand> commands, EffectRegistry registry) =>
        Array(commands, command =>
        {
            switch (command)
            {
                case EffectsCommand effects:
                    return new JsonObject
                    {
                        ["do"] = "effects",
                        ["effects"] = Array(effects.Effects, e => WriteEffect(e, registry)),
                    };
                case SayCommand say:
                    return new JsonObject { ["do"] = "say", ["text"] = say.Text.Value };
                case ChoicesCommand question:
                    return new JsonObject
                    {
                        ["do"] = "choices",
                        ["text"] = question.Text.Value,
                        ["choices"] = Array(question.Choices, choice =>
                        {
                            var written = new JsonObject { ["text"] = choice.Text.Value };
                            if (!choice.Conditions.IsDefaultOrEmpty)
                            {
                                written["conditions"] = ConditionJson.WriteArray(choice.Conditions);
                            }

                            written["commands"] = WriteCommands(choice.Commands, registry);
                            return written;
                        }),
                    };
                case IfCommand branch:
                    return new JsonObject
                    {
                        ["do"] = "if",
                        ["conditions"] = ConditionJson.WriteArray(branch.Conditions),
                        ["then"] = WriteCommands(branch.Then, registry),
                        ["else"] = WriteCommands(branch.Else, registry),
                    };
                case WaitCommand wait:
                    return new JsonObject { ["do"] = "wait", ["ticks"] = wait.Ticks };
                case EndCommand:
                    return new JsonObject { ["do"] = "end" };
                case RepeatCommand loop:
                    return new JsonObject { ["do"] = "repeat", ["commands"] = WriteCommands(loop.Commands, registry) };
                case BreakCommand:
                    return new JsonObject { ["do"] = "break" };
                case CallCommand call:
                    return new JsonObject { ["do"] = "call", ["event"] = call.Event.Value.ToString("D") };
                case NoticeCommand notice:
                    return new JsonObject { ["do"] = "notice", ["text"] = notice.Text.Value };
                case SoundCommand sound:
                    return new JsonObject { ["do"] = "sound", ["sound"] = sound.Sound.Value.ToString("D") };
                case SpawnNpcCommand spawn:
                    return new JsonObject
                    {
                        ["do"] = "spawn", ["npc"] = spawn.Npc.Value.ToString("D"), ["count"] = spawn.Count,
                    };
                case RemoveNpcCommand remove:
                    return new JsonObject { ["do"] = "despawn", ["npc"] = remove.Npc.Value.ToString("D") };
                case HideNpcCommand hide:
                    return new JsonObject { ["do"] = hide.Hidden ? "hide" : "show", ["npc"] = hide.Npc.Value.ToString("D") };
                case LookCommand look:
                    return new JsonObject { ["do"] = "look", ["look"] = look.Look.Value.ToString("D") };
                case TitleCommand title:
                    var titled = new JsonObject { ["do"] = "title" };
                    if (!title.Title.IsEmpty)
                    {
                        titled["text"] = title.Title.Value;
                    }

                    return titled;
                case NameColorCommand name:
                    var colored = new JsonObject { ["do"] = "nameColor" };
                    if (name.Color is { } tint)
                    {
                        colored["color"] = NameColors.Format(tint);
                    }

                    return colored;
                case QuestCommand quest:
                    return new JsonObject
                    {
                        ["do"] = quest.Finish ? "finishQuest" : "giveQuest", ["quest"] = quest.Quest.Value.ToString("D"),
                    };
                case MusicCommand music:
                    var played = new JsonObject { ["do"] = "music" };
                    if (!music.Music.IsEmpty)
                    {
                        played["sound"] = music.Music.Value.ToString("D");
                    }

                    return played;
                case VisualCommand visual:
                    var shown = new JsonObject { ["do"] = "visual", ["visual"] = visual.Visual.Value.ToString("D") };
                    if (visual.AtEvent)
                    {
                        shown["atEvent"] = true;
                    }

                    if (!visual.Npc.IsEmpty)
                    {
                        shown["npc"] = visual.Npc.Value.ToString("D");
                    }

                    return shown;
                case ShopCommand shop:
                    return new JsonObject { ["do"] = "shop", ["shop"] = shop.Shop.Value.ToString("D") };
                case WalkCommand walk:
                    var walked = new JsonObject { ["do"] = "walk", ["direction"] = Name(walk.Direction), ["tiles"] = walk.Tiles };
                    if (!walk.Npc.IsEmpty)
                    {
                        walked["npc"] = walk.Npc.Value.ToString("D");
                    }

                    return walked;
                case FaceCommand face:
                    var faced = new JsonObject { ["do"] = "face" };
                    if (face.Direction != Direction.None)
                    {
                        faced["direction"] = Name(face.Direction);
                    }

                    if (!face.Npc.IsEmpty)
                    {
                        faced["npc"] = face.Npc.Value.ToString("D");
                    }

                    return faced;
                default:
                    throw new InvalidOperationException($"The event command {command.GetType().Name} cannot be written.");
            }
        });

    private static JsonObject Write(SpellDefinition value, EffectRegistry registry)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        if (!value.Icon.IsEmpty)
        {
            json["icon"] = value.Icon.Value.ToString("D");
        }

        if (value.School.Length > 0)
        {
            json["school"] = value.School;
        }

        json["target"] = Name(value.Target);
        json["rangeTiles"] = value.RangeTiles;
        json["radiusTiles"] = value.RadiusTiles;
        json["maxTargets"] = value.MaxTargets;
        json["manaCost"] = value.ManaCost;
        json["healthCost"] = value.HealthCost;
        Optional(json, "costItem", value.CostItem?.Value.ToString("D"));
        json["costItemCount"] = value.CostItemCount;
        json["castTicks"] = value.CastTicks;
        json["cooldownTicks"] = value.CooldownTicks;
        if (value.CooldownGroup.Length > 0)
        {
            json["cooldownGroup"] = value.CooldownGroup;
        }

        json["moveWhileCasting"] = value.MoveWhileCasting;
        json["interruptedByDamage"] = value.InterruptedByDamage;
        json["learnAtLevel"] = value.LearnAtLevel;
        if (!value.Classes.IsDefaultOrEmpty)
        {
            json["classes"] = Array(value.Classes, static c => JsonValue.Create(c.Value.ToString("D")));
        }

        if (!value.Effects.IsDefaultOrEmpty)
        {
            json["effects"] = Array(value.Effects, e => WriteEffect(e, registry));
        }

        if (!value.CasterEffects.IsDefaultOrEmpty)
        {
            json["casterEffects"] = Array(value.CasterEffects, e => WriteEffect(e, registry));
        }

        if (!value.Conditions.IsDefaultOrEmpty)
        {
            json["conditions"] = ConditionJson.WriteArray(value.Conditions);
        }

        json["projectileSpeed"] = value.ProjectileSpeed;
        json["projectilePierce"] = value.ProjectilePierce;
        json["projectileHoming"] = value.ProjectileHoming;
        if (!value.ProjectileSprite.IsEmpty)
        {
            json["projectileSprite"] = value.ProjectileSprite.Value.ToString("D");
        }

        if (!value.CastSound.IsEmpty)
        {
            json["castSound"] = value.CastSound.Value.ToString("D");
        }

        Optional(json, "castingVisual", value.CastingVisual?.Value.ToString("D"));
        Optional(json, "castVisual", value.CastVisual?.Value.ToString("D"));
        Optional(json, "projectileVisual", value.ProjectileVisual?.Value.ToString("D"));
        Optional(json, "impactVisual", value.ImpactVisual?.Value.ToString("D"));

        return json;
    }

    private static JsonObject Write(StatusDefinition value, EffectRegistry registry)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["key"] = value.Key;
        if (!value.Icon.IsEmpty)
        {
            json["icon"] = value.Icon.Value.ToString("D");
        }

        json["polarity"] = Name(value.Polarity);
        json["category"] = Name(value.Category);
        json["preset"] = Name(value.Preset);
        if (value.Tint is { } tint)
        {
            json["tint"] = WriteColor(tint);
        }

        json["durationTicks"] = value.DurationTicks;
        json["countsOffline"] = value.CountsOffline;
        json["endTriggers"] = Array(
            Enum.GetValues<StatusEndTrigger>().Where(f => f != StatusEndTrigger.None && value.EndTriggers.HasFlag(f)),
            static f => JsonValue.Create(Name(f)));
        json["stacking"] = Name(value.Stacking);
        json["maxStacks"] = value.MaxStacks;
        json["maxDurationTicks"] = value.MaxDurationTicks;
        json["restrictions"] = Array(
            Enum.GetValues<StatusRestriction>().Where(f => f != StatusRestriction.None && value.Restrictions.HasFlag(f)),
            static f => JsonValue.Create(Name(f)));
        json["moveSpeedPercent"] = value.MoveSpeedPercent;
        json["shieldAmount"] = value.ShieldAmount;
        json["periodicIntervalTicks"] = value.PeriodicIntervalTicks;
        json["periodicDamage"] = value.PeriodicDamage;
        Optional(json, "periodicDamageType", value.PeriodicDamageType?.Value.ToString("D"));
        json["periodicHeal"] = value.PeriodicHeal;
        json["lightRadiusTiles"] = value.LightRadiusTiles;
        if (!string.IsNullOrEmpty(value.ResistStatKey))
        {
            json["resistStatKey"] = value.ResistStatKey;
        }

        json["resistPerPointPerMille"] = value.ResistPerPointPerMille;
        json["diminishingReturns"] = value.DiminishingReturns;
        if (!value.Modifiers.IsDefaultOrEmpty)
        {
            json["modifiers"] = WriteModifiers(value.Modifiers);
        }

        if (!value.StatModifiers.IsDefaultOrEmpty)
        {
            json["statModifiers"] = WriteStatModifiers(value.StatModifiers);
        }

        if (!value.OnStartEffects.IsDefaultOrEmpty)
        {
            json["onStartEffects"] = Array(value.OnStartEffects, e => WriteEffect(e, registry));
        }

        if (!value.OnEndEffects.IsDefaultOrEmpty)
        {
            json["onEndEffects"] = Array(value.OnEndEffects, e => WriteEffect(e, registry));
        }

        if (!value.OnMaxStackEffects.IsDefaultOrEmpty)
        {
            json["onMaxStackEffects"] = Array(value.OnMaxStackEffects, e => WriteEffect(e, registry));
        }

        if (!value.OnHitEffects.IsDefaultOrEmpty)
        {
            json["onHitEffects"] = Array(value.OnHitEffects, e => WriteEffect(e, registry));
        }

        if (!value.WhenHitEffects.IsDefaultOrEmpty)
        {
            json["whenHitEffects"] = Array(value.WhenHitEffects, e => WriteEffect(e, registry));
        }

        Optional(json, "visual", value.Visual?.Value.ToString("D"));

        return json;
    }

    private static JsonArray Array<T>(IEnumerable<T> values, Func<T, JsonNode> write) =>
        new([.. values.Select(write)]);

    private static void Optional(JsonObject json, string property, string? value)
    {
        if (value is not null)
        {
            json[property] = value;
        }
    }

    private static string Name<T>(T value)
        where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
