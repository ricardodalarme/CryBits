using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>
/// Cross-catalog reference rules: every identity a definition or map names must resolve.
/// </summary>
/// <remarks>
/// A missing reference is reported once per reference site, so an editor can point at the field that
/// must change. The empty identity is treated as an unresolved reference rather than as a valid
/// catalog entry, because no catalog accepts it.
/// </remarks>
internal static class ReferenceRules
{
    /// <summary>Runs the reference rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        foreach (var definition in context.Definitions.Shops.All)
        {
            ValidateShop(context, definition);
        }

        foreach (var definition in context.Definitions.Items.All)
        {
            ValidateItem(context, definition);
        }

        foreach (var definition in context.Definitions.Npcs.All)
        {
            ValidateNpc(context, definition);
        }

        foreach (var definition in context.Definitions.Classes.All)
        {
            ValidateClass(context, definition);
        }

        foreach (var definition in context.Definitions.Tilesets.All)
        {
            ValidateTileset(context, definition);
        }

        foreach (var definition in context.Definitions.Get<DialogueDefinition>().All)
        {
            ValidateDialogue(context, definition);
        }

        foreach (var definition in context.Definitions.Get<QuestDefinition>().All)
        {
            ValidateQuest(context, definition);
        }

        foreach (var definition in context.Definitions.Weathers.All)
        {
            ValidateWeather(context, definition);
        }

        foreach (var definition in context.Definitions.VisualEffects.All)
        {
            ValidateVisualEffect(context, definition);
        }

        ValidateVisualReferences(context);
        ValidateQuestCycles(context);
        ValidateModuleDefinitions(context);

        foreach (var map in context.Maps.All)
        {
            ValidateMap(context, map);
        }
    }

    private static void ValidateWeather(ValidationContext context, WeatherDefinition definition)
    {
        var source = Source("weather", definition.Id);
        foreach (var (asset, name) in new[]
        {
            (definition.Picture, "particle picture"),
            (definition.FogPicture, "fog picture"),
            (definition.Sound, "weather sound"),
            (definition.Thunder, "thunder sound"),
        })
        {
            if (asset is { } id)
            {
                ValidateAsset(context, id, source, name);
            }
        }

        if (definition.Particles is < 0 or > WeatherDefinition.MaxParticles
            || definition.Width is < 1 or > 16
            || definition.Length is < 1 or > 32
            || definition.FallSpeed is < -1000 or > 1000
            || definition.Wind is < -1000 or > 1000
            || definition.Sway is < 0 or > 64
            || definition.Darkness is < 0 or > 100
            || definition.FogOpacity is < 0 or > 100
            || definition.LightningPerMinute is < 0 or > 30)
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                "A weather value is out of range; the editor shows the allowed range of each field.",
                source);
        }
    }

    // A missing effect is only a missing picture, but its maker should hear of it.
    private static void ValidateVisualReferences(ValidationContext context)
    {
        void Check(ContentId<VisualEffectDefinition>? visual, string source, string use)
        {
            if (visual is { } id && !context.Definitions.VisualEffects.TryGet(id, out _))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The {use} effect '{id.Value:D}' does not exist. Choose another or none."),
                    source);
            }
        }

        void Weapon(WeaponProfile? weapon, string source)
        {
            Check(weapon?.SwingVisual, source, "attack");
            Check(weapon?.ProjectileVisual, source, "shot");
            Check(weapon?.ImpactVisual, source, "hit");
        }

        foreach (var spell in context.Definitions.Get<SpellDefinition>().Items)
        {
            var source = Source("spell", spell.Id);
            Check(spell.CastingVisual, source, "casting");
            Check(spell.CastVisual, source, "cast");
            Check(spell.ProjectileVisual, source, "projectile");
            Check(spell.ImpactVisual, source, "impact");
        }

        foreach (var status in context.Definitions.Get<StatusDefinition>().Items)
        {
            Check(status.Visual, Source("status", status.Id), "status");
        }

        foreach (var item in context.Definitions.Items.All)
        {
            Weapon(item.Weapon, Source("item", item.Id));
        }

        foreach (var npc in context.Definitions.Npcs.All)
        {
            Weapon(npc.Weapon, Source("npc", npc.Id));
        }
    }

    private static void ValidateVisualEffect(ValidationContext context, VisualEffectDefinition definition)
    {
        var source = Source("visual effect", definition.Id);
        void Fail(string message) => context.Error(ValidationCodes.InvalidDefinition, message, source);

        if (definition.Sound is { } sound)
        {
            ValidateAsset(context, sound, source, "effect sound");
        }

        if (definition.Particles.IsDefaultOrEmpty && definition.Pictures.IsDefaultOrEmpty && definition.Sound is null
            && definition.LightRadius == 0 && definition.ShakePixels == 0 && definition.FlashOpacity == 0)
        {
            context.Warning(
                ValidationCodes.InvalidDefinition,
                "This effect shows and plays nothing. Add a picture, particles, a light or a sound.",
                source);
        }

        if (definition.Particles.Length > VisualEffectDefinition.MaxParticleGroups)
        {
            Fail(FormattableString.Invariant(
                $"An effect holds at most {VisualEffectDefinition.MaxParticleGroups} groups of particles. Remove some."));
        }

        if (definition.SoundDelayMs is < 0 or > VisualEffectParticles.MaxStartMs)
        {
            Fail(FormattableString.Invariant($"The sound delay must be 0 to {VisualEffectParticles.MaxStartMs} ms."));
        }

        void Value(int value, int minimum, int maximum, string field)
        {
            if (value < minimum || value > maximum)
            {
                Fail(FormattableString.Invariant($"'{field}' must be {minimum} to {maximum}."));
            }
        }

        Value(definition.LightRadius, 0, VisualEffectDefinition.MaxLightRadius, "light radius");
        Value(definition.HitStopMs, 0, VisualEffectDefinition.MaxHitStopMs, "hit stop");
        Value(definition.PushPixels, 0, VisualEffectDefinition.MaxPushPixels, "push");
        Value(definition.VictimFlashMs, 0, VisualEffectDefinition.MaxVictimFlashMs, "character flash");
        Value(definition.LightStartMs, 0, VisualEffectParticles.MaxStartMs, "light start");
        Value(definition.LightMs, 0, VisualEffectDefinition.MaxPulseMs, "light time");
        Value(definition.ShakePixels, 0, VisualEffectDefinition.MaxShakePixels, "shake");
        Value(definition.ShakeMs, 50, 1_000, "shake time");
        Value(definition.FlashMs, 80, 1_000, "flash time");
        if (definition.FlashOpacity != 0)
        {
            Value(definition.FlashOpacity, VisualEffectDefinition.MinFlashOpacity, VisualEffectDefinition.MaxFlashOpacity, "flash strength");
        }

        ValidatePictures(context, definition, source);

        long alive = 0;
        for (var index = 0; index < definition.Particles.Length; index++)
        {
            var group = definition.Particles[index];
            var row = FormattableString.Invariant($"Particles row {index + 1}");
            if (group.Picture is { } picture)
            {
                ValidateAsset(context, picture, source, "particle picture");
            }

            void Range(int value, int minimum, int maximum, string field)
            {
                if (value < minimum || value > maximum)
                {
                    Fail(FormattableString.Invariant($"{row}: '{field}' must be {minimum} to {maximum}, but is {value}."));
                }
            }

            Range(group.Count, 1, VisualEffectParticles.MaxCount, "How many");
            Range(group.LifeMs, VisualEffectParticles.MinLifeMs, VisualEffectParticles.MaxLifeMs, "Life");
            Range(group.StartMs, 0, VisualEffectParticles.MaxStartMs, "Start");
            Range(group.EmitMs, 0, VisualEffectParticles.MaxEmitMs, "Keeps coming");
            Range(group.OffsetX, -VisualEffectParticles.MaxDistance, VisualEffectParticles.MaxDistance, "Right");
            Range(group.OffsetY, -VisualEffectParticles.MaxDistance, VisualEffectParticles.MaxDistance, "Down");
            Range(group.AreaRadius, 0, VisualEffectParticles.MaxDistance, "Start area");
            Range(group.Direction, 0, 359, "Direction");
            Range(group.Spread, 0, 360, "Spread");
            Range(group.Speed, 0, VisualEffectParticles.MaxSpeed, "Speed");
            Range(group.Gravity, -VisualEffectParticles.MaxSpeed, VisualEffectParticles.MaxSpeed, "Gravity");
            Range(group.SizeStart, 1, VisualEffectParticles.MaxSize, "Size");
            Range(group.SizeEnd, 1, VisualEffectParticles.MaxSize, "Size at end");

            // The most that live at once: all of a burst, or those born within one lifetime of a stream.
            alive += group.EmitMs <= 0 || group.EmitMs <= group.LifeMs
                ? Math.Max(0, group.Count)
                : ((long)Math.Max(0, group.Count) * Math.Max(0, group.LifeMs) / group.EmitMs) + 1;
        }

        if (alive > VisualEffectDefinition.MaxAliveParticles)
        {
            Fail(FormattableString.Invariant(
                $"The effect has {alive} particles alive at once; the most is {VisualEffectDefinition.MaxAliveParticles}. Lower 'How many' or 'Life'."));
        }
    }

    private static void ValidatePictures(ValidationContext context, VisualEffectDefinition definition, string source)
    {
        if (definition.Pictures.Length > VisualEffectDefinition.MaxPictures)
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                FormattableString.Invariant($"An effect holds at most {VisualEffectDefinition.MaxPictures} pictures. Remove some."),
                source);
        }

        for (var index = 0; index < definition.Pictures.Length; index++)
        {
            var picture = definition.Pictures[index];
            var row = FormattableString.Invariant($"Pictures row {index + 1}");
            ValidateAsset(context, picture.Picture, source, "effect picture");

            void Range(int value, int minimum, int maximum, string field)
            {
                if (value < minimum || value > maximum)
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant($"{row}: '{field}' must be {minimum} to {maximum}."),
                        source);
                }
            }

            const int far = VisualEffectParticles.MaxDistance;
            Range(picture.Columns, 1, VisualEffectPicture.MaxGrid, "columns");
            Range(picture.Rows, 1, VisualEffectPicture.MaxGrid, "rows");
            Range(picture.FrameMs, VisualEffectPicture.MinFrameMs, VisualEffectPicture.MaxFrameMs, "frame time");
            Range(picture.StartMs, 0, VisualEffectParticles.MaxStartMs, "start");
            Range(picture.DurationMs, 0, VisualEffectPicture.MaxDurationMs, "duration");
            Range(picture.OffsetX, -far, far, "right");
            Range(picture.OffsetY, -far, far, "down");
            Range(picture.ScalePercent, VisualEffectPicture.MinScalePercent, VisualEffectPicture.MaxScalePercent, "size");
        }
    }

    private static void ValidateModuleDefinitions(ValidationContext context)
    {
        foreach (var catalog in context.Definitions.ModuleCatalogs)
        {
            var idProperty = catalog.DefinitionType.GetProperty("Id")!;
            foreach (var definition in catalog.Definitions)
            {
                var id = idProperty.GetValue(definition)!;
                var value = (Guid)id.GetType().GetProperty(nameof(ContentId<ItemDefinition>.Value))!.GetValue(id)!;
                var source = ValidationSources.Definition(DefinitionTypeNames.Of(catalog.DefinitionType), value);
                foreach (var problem in ModuleReferences.Problems(definition))
                {
                    context.Error(ValidationCodes.InvalidModuleDefinition, problem, source);
                }

                foreach (var missing in ModuleReferences.FindMissing(definition, context.Definitions))
                {
                    context.Error(
                        ValidationCodes.MissingModuleReference,
                        FormattableString.Invariant(
                            $"The field '{missing.Field}' refers to {missing.Target.Name} {missing.Id:D}, which does not exist."),
                        source);
                }
            }
        }
    }

    private static void ValidateDialogue(ValidationContext context, DialogueDefinition definition)
    {
        var source = Source("dialogue", definition.Id);
        void Fail(string code, string message) => context.Error(code, message, source);

        if (definition.Nodes.Length == 0)
        {
            Fail(ValidationCodes.InvalidDialogue, "The dialogue has no nodes, so there is nothing to say.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in definition.Nodes)
        {
            if (!keys.Add(node.Key))
            {
                Fail(ValidationCodes.InvalidDialogue, $"Two nodes are named '{node.Key}'. Give each its own key.");
            }
        }

        foreach (var node in definition.Nodes)
        {
            if (node.Choices.Length > DialogueDefinition.MaxChoices)
            {
                Fail(ValidationCodes.InvalidDialogue,
                    FormattableString.Invariant($"Node '{node.Key}' has more than {DialogueDefinition.MaxChoices} choices."));
            }

            if (node.When.MinLevel < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"The dialogue node '{node.Key}' minLevel must not be negative, but it is {node.When.MinLevel}."),
                    source);
            }

            CheckQuest(node.When.Quest, $"node '{node.Key}' field 'when.quest'");
            foreach (var choice in node.Choices)
            {
                if (choice.When.MinLevel < 0)
                {
                    context.Error(
                        ValidationCodes.InvalidLimit,
                        FormattableString.Invariant(
                            $"A choice of node '{node.Key}' has a negative minLevel of {choice.When.MinLevel}."),
                        source);
                }

                if (choice.StartsQuest is not null && choice.FinishesQuest is not null)
                {
                    Fail(
                        ValidationCodes.InvalidDialogue,
                        $"A choice of node '{node.Key}' cannot both start and finish a quest.");
                }

                CheckQuest(choice.When.Quest, $"node '{node.Key}' field 'when.quest'");
                CheckQuest(choice.StartsQuest, $"node '{node.Key}' field 'startsQuest'");
                CheckQuest(choice.FinishesQuest, $"node '{node.Key}' field 'finishesQuest'");
                if (choice.Next is { } next && !keys.Contains(next))
                {
                    Fail(ValidationCodes.InvalidDialogue,
                        $"A choice of node '{node.Key}' goes to '{next}', but no node has that key.");
                }
            }
        }

        void CheckQuest(ContentId<QuestDefinition>? quest, string field)
        {
            if (quest is { } id && !context.Definitions.Get<QuestDefinition>().TryGet(id, out _))
            {
                Fail(ValidationCodes.MissingQuest,
                    FormattableString.Invariant(
                        $"The dialogue {field} references the quest '{id.Value:D}', which does not exist in the quest catalog."));
            }
        }
    }

    private static void ValidateQuest(ValidationContext context, QuestDefinition definition)
    {
        var source = Source("quest", definition.Id);
        void Fail(string code, string message) => context.Error(code, message, source);

        if (definition.Objectives.Length == 0)
        {
            Fail(ValidationCodes.InvalidQuest, "A quest needs at least one objective.");
        }

        if (definition.Objectives.Length > QuestDefinition.MaxObjectives)
        {
            Fail(ValidationCodes.InvalidQuest,
                FormattableString.Invariant($"A quest can have at most {QuestDefinition.MaxObjectives} objectives."));
        }

        foreach (var objective in definition.Objectives)
        {
            var kinds = (objective.Kill.HasValue ? 1 : 0)
                + (objective.Item.HasValue ? 1 : 0)
                + (objective.Talk.HasValue ? 1 : 0)
                + (objective.Reach.HasValue ? 1 : 0)
                + (string.IsNullOrEmpty(objective.Variable) ? 0 : 1);
            if (kinds != 1 || objective.Count <= 0)
            {
                Fail(ValidationCodes.InvalidQuest,
                    "An objective needs exactly one of 'kill', 'item', 'talk', 'reach' or 'variable', and a 'count' above zero.");
            }

            if (objective.Talk is { } speaker)
            {
                if (!context.TryGetNpc(speaker, out var spoken))
                {
                    Fail(ValidationCodes.MissingNpc,
                        FormattableString.Invariant(
                            $"The quest objective field 'talk' references the NPC '{speaker.Value:D}', which does not exist."));
                }
                else if (spoken.Conversation is null && spoken.Dialogue is null && spoken.Shop is null)
                {
                    Fail(ValidationCodes.InvalidQuest, "An NPC to talk to needs a dialogue, a line or a shop.");
                }
            }

            if (objective.Reach is { } place && !context.Snapshot.Maps.TryGet(place, out _))
            {
                Fail(ValidationCodes.InvalidQuest,
                    FormattableString.Invariant(
                        $"The quest objective field 'reach' names the map '{place.Value:D}', which does not exist."));
            }

            if (!string.IsNullOrEmpty(objective.Variable))
            {
                if (!VariableDefinition.IsValidKey(objective.Variable))
                {
                    Fail(ValidationCodes.InvalidQuest, "A variable goal needs a variable name such as 'bridge.built'.");
                }

                // Only a number or switch of the player is read; anything else would never complete.
                var declared = context.Definitions.Variables.Items.Where(one => one.Key == objective.Variable).ToList();
                if (declared.Count > 0
                    && !declared.Any(static one =>
                        one.Scope == VariableScope.Character && one.Kind != VariableType.Text))
                {
                    Fail(ValidationCodes.InvalidQuest,
                        FormattableString.Invariant(
                            $"The goal variable '{objective.Variable}' must be a switch or number of the character."));
                }

                if (objective.Label.IsEmpty)
                {
                    Fail(ValidationCodes.InvalidQuest, "A variable goal needs goal text, or players cannot know what to do.");
                }
            }

            if (objective.Kill is { } npc && !context.TryGetNpc(npc, out _))
            {
                Fail(ValidationCodes.MissingNpc,
                    FormattableString.Invariant(
                        $"The quest objective field 'kill' references the NPC '{npc.Value:D}', which does not exist in the NPC catalog."));
            }

            if (objective.Item is { } item && !context.TryGetItem(item, out _))
            {
                Fail(ValidationCodes.MissingItem,
                    FormattableString.Invariant(
                        $"The quest objective field 'item' references the item '{item.Value:D}', which does not exist in the item catalog."));
            }
        }

        foreach (var reward in definition.Rewards)
        {
            if (!context.TryGetItem(reward.Item, out _))
            {
                Fail(ValidationCodes.MissingItem,
                    FormattableString.Invariant(
                        $"The reward field 'rewards' references the item '{reward.Item.Value:D}', which does not exist in the item catalog."));
            }
            else if (reward.Amount <= 0)
            {
                Fail(ValidationCodes.InvalidQuest,
                    FormattableString.Invariant(
                        $"The reward '{reward.Item.Value:D}' needs an amount above zero, but it is {reward.Amount}."));
            }
        }

        if (definition.Requires is { } required
            && (required == definition.Id || !context.Definitions.Get<QuestDefinition>().TryGet(required, out _)))
        {
            Fail(ValidationCodes.MissingQuest, "The quest field 'requires' must name another existing quest.");
        }
    }

    private static void ValidateQuestCycles(ValidationContext context)
    {
        var quests = context.Definitions.Get<QuestDefinition>();
        foreach (var definition in quests.All)
        {
            if (definition.Requires is not { } required || required == definition.Id)
            {
                continue;
            }

            var visited = new HashSet<Guid> { definition.Id.Value };
            ContentId<QuestDefinition>? current = required;
            while (current is { } id && quests.TryGet(id, out var quest))
            {
                if (!visited.Add(id.Value))
                {
                    context.Error(
                        ValidationCodes.InvalidQuest,
                        FormattableString.Invariant(
                            $"The quest prerequisite chain of '{definition.Id.Value:D}' forms a cycle."),
                        Source("quest", definition.Id));
                    break;
                }

                current = quest.Requires;
            }
        }
    }

    private static void ValidateShop(ValidationContext context, ShopDefinition definition)
    {
        var source = Source("shop", definition.Id);
        foreach (var entry in definition.Items)
        {
            if (!context.TryGetItem(entry.Item, out _))
            {
                context.Error(
                    ValidationCodes.MissingItem,
                    FormattableString.Invariant(
                        $"The shop offers the item '{entry.Item.Value:D}', which does not exist in the item catalog."),
                    source);
            }
        }
    }

    private static void ValidateItem(ValidationContext context, ItemDefinition definition)
    {
        var source = Source("item", definition.Id);
        ValidateAsset(context, definition.Icon, source, "icon");

        if (definition.RequiredClass is { } requiredClass && !context.TryGetClass(requiredClass, out _))
        {
            context.Error(
                ValidationCodes.MissingClass,
                FormattableString.Invariant(
                    $"The required class '{requiredClass.Value:D}' does not exist in the class catalog."),
                source);
        }

        if (definition.Weapon is { } weapon)
        {
            if (!weapon.ProjectileSprite.IsEmpty)
            {
                ValidateAsset(context, weapon.ProjectileSprite, source, "projectile picture");
            }

            if (!weapon.SwingSound.IsEmpty)
            {
                ValidateAsset(context, weapon.SwingSound, source, "swing sound");
            }
        }

        if (definition.Appearance is { } appearance)
        {
            foreach (var layer in appearance.AddLayers)
            {
                ValidateLookLayerSheet(context, layer, source, "item appearance layer");
            }
        }
    }

    private static void ValidateNpc(ValidationContext context, NpcDefinition definition)
    {
        var source = Source("npc", definition.Id);
        ValidateAsset(context, definition.Sprite, source, "sprite");

        if (definition.RareVersion is { } rare && (rare == definition.Id || !context.Definitions.Npcs.TryGet(rare, out _)))
        {
            context.Error(
                ValidationCodes.InvalidRules,
                "The rare version of an NPC must be another NPC that exists.",
                source);
        }

        foreach (var rule in definition.Rules)
        {
            if (rule.Spell is { } spell && !context.Definitions.Get<SpellDefinition>().TryGet(spell, out _))
            {
                context.Error(
                    ValidationCodes.InvalidRules,
                    FormattableString.Invariant($"A behaviour rule casts the spell '{spell.Value:D}', which does not exist."),
                    source);
            }

            if (rule.Npc is { } helper && !context.Definitions.Get<NpcDefinition>().TryGet(helper, out _))
            {
                context.Error(
                    ValidationCodes.InvalidRules,
                    FormattableString.Invariant($"A behaviour rule summons the NPC '{helper.Value:D}', which does not exist."),
                    source);
            }
        }

        if (definition.Weapon is { } weapon)
        {
            if (!weapon.ProjectileSprite.IsEmpty)
            {
                ValidateAsset(context, weapon.ProjectileSprite, source, "projectile picture");
            }

            if (!weapon.SwingSound.IsEmpty)
            {
                ValidateAsset(context, weapon.SwingSound, source, "swing sound");
            }
        }

        if (definition.Shop is { } shop && !context.TryGetShop(shop, out _))
        {
            context.Error(
                ValidationCodes.MissingShop,
                FormattableString.Invariant($"The shop '{shop.Value:D}' does not exist in the shop catalog."),
                source);
        }

        if (definition.Conversation is { } conversation
            && !context.Definitions.Get<DialogueDefinition>().TryGet(conversation, out _))
        {
            context.Error(
                ValidationCodes.MissingDialogue,
                FormattableString.Invariant(
                    $"The NPC field 'conversation' references the conversation '{conversation.Value:D}', which does not exist in the dialogue catalog."),
                source);
        }

        foreach (var drop in definition.Drops)
        {
            if (!context.TryGetItem(drop.Item, out _))
            {
                context.Error(
                    ValidationCodes.MissingItem,
                    FormattableString.Invariant(
                        $"The loot table references the item '{drop.Item.Value:D}', which does not exist in the item catalog."),
                    source);
            }
        }
    }

    private static void ValidateClass(ValidationContext context, ClassDefinition definition)
    {
        var source = Source("class", definition.Id);
        ValidateAsset(context, definition.Sprite, source, "sprite");

        if (definition.FemaleSprite is { } female)
        {
            ValidateAsset(context, female, source, "female sprite");
        }

        if (definition.ParentClass is { } parent)
        {
            if (parent == definition.Id)
            {
                context.Error(ValidationCodes.MissingClass, "A class cannot be promoted from itself.", source);
            }
            else if (!context.TryGetClass(parent, out _))
            {
                context.Error(
                    ValidationCodes.MissingClass,
                    FormattableString.Invariant($"The parent class '{parent.Value:D}' does not exist in the class catalog."),
                    source);
            }
        }

        if (!context.TryGetMap(definition.StartMap, out _))
        {
            context.Error(
                ValidationCodes.MissingMap,
                FormattableString.Invariant(
                    $"The starting map '{definition.StartMap.Value:D}' does not exist in the map catalog."),
                source);
        }

        foreach (var stack in definition.StartingItems)
        {
            if (!context.TryGetItem(stack.Item, out _))
            {
                context.Error(
                    ValidationCodes.MissingStartItem,
                    FormattableString.Invariant(
                        $"The starting item '{stack.Item.Value:D}' does not exist in the item catalog."),
                    source);
            }
        }

        foreach (var look in definition.Looks)
        {
            foreach (var layer in look.Layers)
            {
                ValidateLookLayerSheet(context, layer, source, "look layer");
            }
        }
    }

    private static void ValidateLookLayerSheet(
        ValidationContext context,
        LookLayer layer,
        string source,
        string reference)
    {
        if (!context.HasAsset(layer.Sheet))
        {
            ValidateAsset(context, layer.Sheet, source, reference);
            return;
        }

        context.Assets.TryGet(layer.Sheet, out var descriptor);
        // A held layer can be one picture, such as a sword or a hat.
        if (descriptor?.Kind != CryBits.Content.Assets.AssetKind.SpriteSheet
            && !(layer.HeldAt != CryBits.Content.Assets.AnchorPoint.None
                && descriptor?.Kind == CryBits.Content.Assets.AssetKind.Texture))
        {
            context.Error(
                ValidationCodes.InvalidLook,
                FormattableString.Invariant(
                    $"The {reference} asset '{layer.Sheet.Value:D}' must be a sprite sheet."),
                source);
        }
    }

    private static void ValidateTileset(ValidationContext context, TilesetDefinition definition)
    {
        ValidateAsset(context, definition.Texture, Source("tileset", definition.Id), "texture");
    }

    private static void ValidateMap(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        var source = ValidationSources.Map(definition.Id);

        ValidateChunkLayers(context, map);

        foreach (var asset in definition.AssetPalette)
        {
            // An empty palette slot is the model's "nothing here" cell, not a broken reference.
            if (!asset.IsEmpty)
            {
                ValidateAsset(context, asset, source, "asset palette entry");
            }
        }

        if (definition.Environment.Music is { } music)
        {
            ValidateAsset(context, music, source, "music");
        }

        if (definition.Environment.FogTexture is { } fog)
        {
            ValidateAsset(context, fog, source, "fog texture");
        }

        if (definition.Environment.AmbientSound is { } ambient)
        {
            ValidateAsset(context, ambient, source, "ambient sound");
        }

        if (definition.Environment.StepSound is { } step)
        {
            ValidateAsset(context, step, source, "step sound");
        }

        if (definition.Minimap.Picture is { } minimapPicture)
        {
            ValidateAsset(context, minimapPicture, source, "minimap picture");
            if (context.Assets.TryGet(minimapPicture, out var minimapAsset)
                && minimapAsset.Kind != CryBits.Content.Assets.AssetKind.Texture)
            {
                context.Error(
                    ValidationCodes.InvalidDescriptor,
                    FormattableString.Invariant(
                        $"The minimap picture asset '{minimapPicture.Value:D}' must be a texture."),
                    source);
            }
        }

        if (definition.Environment.Weather is { } weather && !context.Definitions.Weathers.TryGet(weather, out _))
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                "The map names a weather that does not exist.",
                source);
        }

        foreach (var placement in definition.Npcs)
        {
            foreach (var other in placement.Others)
            {
                if (!context.TryGetNpc(other.Npc, out _))
                {
                    context.Error(
                        ValidationCodes.MissingNpc,
                        FormattableString.Invariant(
                            $"The NPC placement references the NPC '{other.Npc.Value:D}', which does not exist in the NPC catalog."),
                        ValidationSources.NpcPlacement(definition.Id, placement.Position));
                }
            }

            if (!context.TryGetNpc(placement.Npc, out _))
            {
                context.Error(
                    ValidationCodes.MissingNpc,
                    FormattableString.Invariant(
                        $"The NPC placement references the NPC '{placement.Npc.Value:D}', which does not exist in the NPC catalog."),
                    ValidationSources.NpcPlacement(definition.Id, placement.Position));
            }
        }

        if (definition.Death.Respawn is { } respawn && !context.TryGetMap(respawn.Map, out _))
        {
            context.Error(
                ValidationCodes.MissingMap,
                FormattableString.Invariant(
                    $"The respawn map '{respawn.Map.Value:D}' does not exist in the map catalog."),
                ValidationSources.Map(definition.Id));
        }

        foreach (var warp in definition.Warps)
        {
            if (!context.TryGetMap(warp.Target.Map, out _))
            {
                context.Error(
                    ValidationCodes.MissingMap,
                    FormattableString.Invariant(
                        $"The warp destination map '{warp.Target.Map.Value:D}' does not exist in the map catalog."),
                    ValidationSources.Warp(definition.Id, warp.From));
            }
        }
    }

    /// <summary>Validates every tile asset index against the map's map-scoped palette.</summary>
    /// <remarks>
    /// An index addresses the palette, not the asset catalog directly (ADR-025). Empty layers carry
    /// no tiles and are skipped. Each distinct out-of-range index is reported once per layer, so a
    /// uniformly broken layer produces one pointer instead of 1024 identical diagnostics.
    /// </remarks>
    private static void ValidateChunkLayers(ValidationContext context, MapContent map)
    {
        var paletteLength = map.Definition.AssetPaletteLength;

        foreach (var coord in MapIteration.SortedChunkCoordinates(map))
        {
            var chunk = map.Chunks[coord];
            ValidateLayer(context, map, coord, chunk.Ground, "ground", paletteLength);
            ValidateLayer(context, map, coord, chunk.Fringe, "fringe", paletteLength);
        }
    }

    private static void ValidateLayer(
        ValidationContext context,
        MapContent map,
        ChunkCoord coord,
        TileLayer layer,
        string layerName,
        int paletteLength)
    {
        if (layer.IsEmpty)
        {
            return;
        }

        var source = ValidationSources.Chunk(map.Definition.Id, coord);
        var reported = new HashSet<ushort>();

        foreach (var index in layer.AssetIndex)
        {
            if (map.Definition.IsValidAssetIndex(index) || !reported.Add(index))
            {
                continue;
            }

            context.Error(
                ValidationCodes.InvalidPaletteIndex,
                FormattableString.Invariant(
                    $"The {layerName} layer asset index {index} is outside the {paletteLength}-entry map asset palette."),
                source);
        }
    }

    private static void ValidateAsset(ValidationContext context, AssetId id, string source, string reference)
    {
        if (!context.HasAsset(id))
        {
            context.Error(
                ValidationCodes.MissingAsset,
                FormattableString.Invariant(
                    $"The {reference} asset '{id.Value:D}' does not exist in the asset catalog."),
                source);
        }
    }

    private static string Source<T>(string kind, ContentId<T> id) =>
        ValidationSources.Definition(kind, id.Value);
}
