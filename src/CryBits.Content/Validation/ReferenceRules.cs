using CryBits.Content.Assets;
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
        ValidateEveryReference(context);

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

        foreach (var definition in context.Definitions.Get<CutsceneDefinition>().All)
        {
            ValidateCutscene(context, definition);
        }

        ValidateEmotes(context);
        ValidateChatChannels(context);
        ValidateQuestCycles(context);
        ValidateModuleDefinitions(context);

        foreach (var map in context.Maps.All)
        {
            ValidateMap(context, map);
        }
    }

    // Every definition, asset and map a built-in definition names must exist. Effects, conditions and event
    // commands are checked by their own rules, which know what each one needs.
    private static void ValidateEveryReference(ValidationContext context)
    {
        foreach (var catalog in context.Definitions.Catalogs)
        {
            var type = ContentType.Of(catalog.DefinitionType);
            if (!type.IsBuiltIn)
            {
                continue;
            }

            foreach (var definition in catalog.Definitions)
            {
                var source = ValidationSources.Definition(type.Name, type.IdOf(definition));
                ContentWalk.Visit(definition, site => CheckReference(context, site, source));
            }
        }
    }

    private static bool CheckReference(ValidationContext context, ContentSite site, string source)
    {
        void Missing(string code, string what, Guid id) =>
            context.Error(
                code,
                FormattableString.Invariant(
                    $"The field '{site.Field}' refers to the {what} '{id:D}', which does not exist."
                ),
                source
            );

        switch (site.Value)
        {
            case Effect or Condition or EventCommand or CutsceneStep:
                return false;
            case AssetId asset:
                // An empty identity means "none", unless the field has to name something.
                if ((!asset.IsEmpty || site.Required) && !context.HasAsset(asset))
                {
                    Missing(ValidationCodes.MissingAsset, "asset", asset.Value);
                }

                return false;
            case MapId map:
                if (!context.TryGetMap(map, out _))
                {
                    Missing(ValidationCodes.MissingMap, "map", map.Value);
                }

                return false;
        }

        if (!ContentWalk.IsDefinitionReference(site.Value, out var target, out var id))
        {
            return true;
        }

        if (context.Definitions.Knows(target, id) == false)
        {
            Missing(CodeFor(target, site.Field), ContentType.Of(target).Name, id);
        }

        return false;
    }

    private static string CodeFor(Type target, string field) =>
        target switch
        {
            _ when target == typeof(ItemDefinition) && field.StartsWith("startingItems", StringComparison.Ordinal) =>
                ValidationCodes.MissingStartItem,
            _ when target == typeof(ItemDefinition) || target == typeof(LootTableDefinition) =>
                ValidationCodes.MissingItem,
            _ when target == typeof(ClassDefinition) => ValidationCodes.MissingClass,
            _ when target == typeof(NpcDefinition) => ValidationCodes.MissingNpc,
            _ when target == typeof(ShopDefinition) => ValidationCodes.MissingShop,
            _ when target == typeof(DialogueDefinition) => ValidationCodes.MissingDialogue,
            _ when target == typeof(QuestDefinition) => ValidationCodes.MissingQuest,
            _ when target == typeof(SpellDefinition) || target == typeof(SummonDefinition) =>
                ValidationCodes.InvalidEffect,
            _ => ValidationCodes.InvalidDefinition,
        };

    private static void ValidateCutscene(ValidationContext context, CutsceneDefinition definition)
    {
        var source = Source("cutscene", definition.Id);
        void Fail(string message) => context.Error(ValidationCodes.InvalidDefinition, message, source);

        if (definition.Steps.IsDefaultOrEmpty)
        {
            Fail("The cutscene has no steps. Add one, such as a camera move.");
            return;
        }

        if (definition.Steps.Length > CutsceneDefinition.MaxSteps)
        {
            Fail(FormattableString.Invariant($"A cutscene has at most {CutsceneDefinition.MaxSteps} steps."));
        }

        for (var index = 0; index < definition.Steps.Length; index++)
        {
            var step = definition.Steps[index];
            // Counted from one, as the editor numbers its rows.
            var at = FormattableString.Invariant($"Step {index + 1} ");
            if (step.At < 0 || step.Duration < 0 || (long)step.At + step.Duration > CutsceneDefinition.MaxTicks)
            {
                Fail(at + FormattableString.Invariant($"starts and ends within {CutsceneDefinition.MaxTicks} ticks."));
            }

            if (
                step is CameraStep { Focus: CameraFocus.Npc } camera
                && !context.Definitions.Npcs.TryGet(camera.Npc, out _)
            )
            {
                Fail(at + "looks at an NPC that does not exist.");
            }

            if (step is TitleStep { Text.IsEmpty: true } or DialogueStep { Text.IsEmpty: true })
            {
                Fail(at + "shows no words.");
            }

            if (step is ZoomStep { Percent: < ZoomStep.MinPercent or > ZoomStep.MaxPercent })
            {
                Fail(
                    at
                        + FormattableString.Invariant(
                            $"zooms between {ZoomStep.MinPercent} and {ZoomStep.MaxPercent} percent."
                        )
                );
            }

            if (step is ShakeStep { Pixels: < 1 or > ShakeStep.MaxPixels })
            {
                Fail(at + FormattableString.Invariant($"shakes by 1 to {ShakeStep.MaxPixels} pixels."));
            }

            if (step is AppearStep { Npc.IsEmpty: false } appear && !context.Definitions.Npcs.TryGet(appear.Npc, out _))
            {
                Fail(at + "brings on an NPC that does not exist.");
            }

            var actor = step switch
            {
                AppearStep => null,
                ActorStep acting => acting.Actor,
                CameraStep { Focus: CameraFocus.Actor } looking => looking.Actor,
                _ => null,
            };
            if (
                step is AppearStep { Actor: null or "" }
                || (
                    actor is not null
                    && !definition.Steps.OfType<AppearStep>().Any(one => one.Actor == actor && one.At <= step.At)
                )
            )
            {
                Fail(at + "names an actor that has not appeared by then. Give an 'appear' step first.");
            }

            if (step is EmoteStep { Emote: null or "" })
            {
                Fail(at + "needs the name of an animation.");
            }

            if (
                step
                is PictureStep { Picture.IsEmpty: true }
                    or MusicStep { Music.IsEmpty: true }
                    or SoundStep { Sound.IsEmpty: true }
            )
            {
                Fail(at + "needs a file from the game's assets.");
            }

            var (file, kind) = step switch
            {
                PictureStep picture => (picture.Picture, AssetKind.Texture),
                MusicStep music => (music.Music, AssetKind.Music),
                SoundStep sound => (sound.Sound, AssetKind.Sound),
                _ => (default, default),
            };
            if (!file.IsEmpty && context.Assets.TryGet(file, out var asset) && asset.Kind != kind)
            {
                Fail(at + FormattableString.Invariant($"needs a {kind} file."));
            }

            if (step is PictureStep { Percent: < 1 or > 1000 })
            {
                Fail(at + "shows a picture at 1 to 1000 percent.");
            }
        }

        if (definition.Length() == 0)
        {
            Fail("The cutscene takes no time. Give a step a duration.");
        }
    }

    private static void ValidateWeather(ValidationContext context, WeatherDefinition definition)
    {
        var source = Source("weather", definition.Id);

        if (
            definition.Particles is < 0 or > WeatherDefinition.MaxParticles
            || definition.Width is < 1 or > 16
            || definition.Length is < 1 or > 32
            || definition.FallSpeed is < -1000 or > 1000
            || definition.Wind is < -1000 or > 1000
            || definition.Sway is < 0 or > 64
            || definition.Darkness is < 0 or > 100
            || definition.FogOpacity is < 0 or > 100
            || definition.LightningPerMinute is < 0 or > 30
        )
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                "A weather value is out of range; the editor shows the allowed range of each field.",
                source
            );
        }
    }

    private static void ValidateChatChannels(ValidationContext context)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal) { "w", "r", "help" };
        foreach (var definition in context.Definitions.Get<ChatChannelDefinition>().All)
        {
            var source = Source("chat channel", definition.Id);
            var command = definition.Command;
            if (
                command.Length is 0 or > ChatChannelDefinition.MaxCommandLength
                || !command.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c))
            )
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    "Give the channel a command of 1 to 16 lower case letters or digits, such as g.",
                    source
                );
            }
            else if (!taken.Add(command))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    $"The command /{command} is already used; give every channel its own. w, r and help are the engine's.",
                    source
                );
            }
        }
    }

    private static void ValidateVisualEffect(ValidationContext context, VisualEffectDefinition definition)
    {
        var source = Source("visual effect", definition.Id);
        void Fail(string message) => context.Error(ValidationCodes.InvalidDefinition, message, source);

        if (
            definition.Particles.IsDefaultOrEmpty
            && definition.Pictures.IsDefaultOrEmpty
            && definition.Sound is null
            && definition.LightRadius == 0
            && definition.ShakePixels == 0
            && definition.FlashOpacity == 0
        )
        {
            context.Warning(
                ValidationCodes.InvalidDefinition,
                "This effect shows and plays nothing. Add a picture, particles, a light or a sound.",
                source
            );
        }

        if (definition.Particles.Length > VisualEffectDefinition.MaxParticleGroups)
        {
            Fail(
                FormattableString.Invariant(
                    $"An effect holds at most {VisualEffectDefinition.MaxParticleGroups} groups of particles. Remove some."
                )
            );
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
            Value(
                definition.FlashOpacity,
                VisualEffectDefinition.MinFlashOpacity,
                VisualEffectDefinition.MaxFlashOpacity,
                "flash strength"
            );
        }

        ValidatePictures(context, definition, source);

        long alive = 0;
        for (var index = 0; index < definition.Particles.Length; index++)
        {
            var group = definition.Particles[index];
            var row = FormattableString.Invariant($"Particles row {index + 1}");
            void Range(int value, int minimum, int maximum, string field)
            {
                if (value < minimum || value > maximum)
                {
                    Fail(
                        FormattableString.Invariant($"{row}: '{field}' must be {minimum} to {maximum}, but is {value}.")
                    );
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
            alive +=
                group.EmitMs <= 0 || group.EmitMs <= group.LifeMs
                    ? Math.Max(0, group.Count)
                    : ((long)Math.Max(0, group.Count) * Math.Max(0, group.LifeMs) / group.EmitMs) + 1;
        }

        if (alive > VisualEffectDefinition.MaxAliveParticles)
        {
            Fail(
                FormattableString.Invariant(
                    $"The effect has {alive} particles alive at once; the most is {VisualEffectDefinition.MaxAliveParticles}. Lower 'How many' or 'Life'."
                )
            );
        }
    }

    private static void ValidatePictures(ValidationContext context, VisualEffectDefinition definition, string source)
    {
        if (definition.Pictures.Length > VisualEffectDefinition.MaxPictures)
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                FormattableString.Invariant(
                    $"An effect holds at most {VisualEffectDefinition.MaxPictures} pictures. Remove some."
                ),
                source
            );
        }

        for (var index = 0; index < definition.Pictures.Length; index++)
        {
            var picture = definition.Pictures[index];
            var row = FormattableString.Invariant($"Pictures row {index + 1}");
            void Range(int value, int minimum, int maximum, string field)
            {
                if (value < minimum || value > maximum)
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant($"{row}: '{field}' must be {minimum} to {maximum}."),
                        source
                    );
                }
            }

            const int Far = VisualEffectParticles.MaxDistance;
            Range(picture.Columns, 1, VisualEffectPicture.MaxGrid, "columns");
            Range(picture.Rows, 1, VisualEffectPicture.MaxGrid, "rows");
            Range(picture.FrameMs, VisualEffectPicture.MinFrameMs, VisualEffectPicture.MaxFrameMs, "frame time");
            Range(picture.StartMs, 0, VisualEffectParticles.MaxStartMs, "start");
            Range(picture.DurationMs, 0, VisualEffectPicture.MaxDurationMs, "duration");
            Range(picture.OffsetX, -Far, Far, "right");
            Range(picture.OffsetY, -Far, Far, "down");
            Range(
                picture.ScalePercent,
                VisualEffectPicture.MinScalePercent,
                VisualEffectPicture.MaxScalePercent,
                "size"
            );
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
                var value = (Guid)id.GetType().GetProperty(nameof(ContentId<>.Value))!.GetValue(id)!;
                var source = ValidationSources.Definition(ContentType.Of(catalog.DefinitionType).Name, value);
                foreach (var problem in ModuleReferences.Problems(definition))
                {
                    context.Error(ValidationCodes.InvalidModuleDefinition, problem, source);
                }

                foreach (var missing in ModuleReferences.FindMissing(definition, context.Definitions))
                {
                    context.Error(
                        ValidationCodes.MissingModuleReference,
                        FormattableString.Invariant(
                            $"The field '{missing.Field}' refers to {missing.Target.Name} {missing.Id:D}, which does not exist."
                        ),
                        source
                    );
                }
            }
        }
    }

    private static void ValidateEmotes(ValidationContext context)
    {
        var commands = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in context.Definitions.Emotes.All)
        {
            var source = Source("emote", definition.Id);
            foreach (var problem in definition.Validate())
            {
                context.Error(ValidationCodes.InvalidEmote, problem, source);
            }

            if (!commands.Add(definition.Command))
            {
                context.Error(
                    ValidationCodes.InvalidEmote,
                    $"Two gestures use the command '/{definition.Command}'. Give each its own.",
                    source
                );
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
                Fail(
                    ValidationCodes.InvalidDialogue,
                    FormattableString.Invariant(
                        $"Node '{node.Key}' has more than {DialogueDefinition.MaxChoices} choices."
                    )
                );
            }

            if (node.When.MinLevel < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"The dialogue node '{node.Key}' minLevel must not be negative, but it is {node.When.MinLevel}."
                    ),
                    source
                );
            }

            foreach (var choice in node.Choices)
            {
                if (choice.When.MinLevel < 0)
                {
                    context.Error(
                        ValidationCodes.InvalidLimit,
                        FormattableString.Invariant(
                            $"A choice of node '{node.Key}' has a negative minLevel of {choice.When.MinLevel}."
                        ),
                        source
                    );
                }

                if (choice.StartsQuest is not null && choice.FinishesQuest is not null)
                {
                    Fail(
                        ValidationCodes.InvalidDialogue,
                        $"A choice of node '{node.Key}' cannot both start and finish a quest."
                    );
                }

                if (choice.Next is { } next && !keys.Contains(next))
                {
                    Fail(
                        ValidationCodes.InvalidDialogue,
                        $"A choice of node '{node.Key}' goes to '{next}', but no node has that key."
                    );
                }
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
            Fail(
                ValidationCodes.InvalidQuest,
                FormattableString.Invariant($"A quest can have at most {QuestDefinition.MaxObjectives} objectives.")
            );
        }

        foreach (var objective in definition.Objectives)
        {
            var kinds =
                (objective.Kill.HasValue ? 1 : 0)
                + (objective.Item.HasValue ? 1 : 0)
                + (objective.Talk.HasValue ? 1 : 0)
                + (objective.Reach.HasValue ? 1 : 0)
                + (string.IsNullOrEmpty(objective.Variable) ? 0 : 1);
            if (kinds != 1 || objective.Count <= 0)
            {
                Fail(
                    ValidationCodes.InvalidQuest,
                    "An objective needs exactly one of 'kill', 'item', 'talk', 'reach' or 'variable', and a 'count' above zero."
                );
            }

            if (objective.Talk is { } speaker)
            {
                if (
                    context.TryGetNpc(speaker, out var spoken)
                    && spoken.Conversation is null
                    && spoken.Dialogue is null
                    && spoken.Shop is null
                )
                {
                    Fail(ValidationCodes.InvalidQuest, "An NPC to talk to needs a dialogue, a line or a shop.");
                }
            }

            if (!string.IsNullOrEmpty(objective.Variable))
            {
                if (!VariableDefinition.IsValidKey(objective.Variable))
                {
                    Fail(ValidationCodes.InvalidQuest, "A variable goal needs a variable name such as 'bridge.built'.");
                }

                // Only a number or switch of the player is read; anything else would never complete.
                var declared = context.Definitions.Variables.Items.Where(one => one.Key == objective.Variable).ToList();
                if (
                    declared.Count > 0
                    && !declared.Any(static one =>
                        one.Scope == VariableScope.Character && one.Kind != VariableType.Text
                    )
                )
                {
                    Fail(
                        ValidationCodes.InvalidQuest,
                        FormattableString.Invariant(
                            $"The goal variable '{objective.Variable}' must be a switch or number of the character."
                        )
                    );
                }

                if (objective.Label.IsEmpty)
                {
                    Fail(
                        ValidationCodes.InvalidQuest,
                        "A variable goal needs goal text, or players cannot know what to do."
                    );
                }
            }
        }

        foreach (var reward in definition.Rewards)
        {
            if (reward.Amount <= 0)
            {
                Fail(
                    ValidationCodes.InvalidQuest,
                    FormattableString.Invariant(
                        $"The reward '{reward.Item.Value:D}' needs an amount above zero, but it is {reward.Amount}."
                    )
                );
            }
        }

        if (definition.Requires == definition.Id)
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
                            $"The quest prerequisite chain of '{definition.Id.Value:D}' forms a cycle."
                        ),
                        Source("quest", definition.Id)
                    );
                    break;
                }

                current = quest.Requires;
            }
        }
    }

    private static void ValidateItem(ValidationContext context, ItemDefinition definition)
    {
        var source = Source("item", definition.Id);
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
        if (definition.RareVersion == definition.Id)
        {
            context.Error(
                ValidationCodes.InvalidRules,
                "The rare version of an NPC must be another NPC that exists.",
                Source("npc", definition.Id)
            );
        }
    }

    private static void ValidateClass(ValidationContext context, ClassDefinition definition)
    {
        var source = Source("class", definition.Id);
        if (definition.ParentClass == definition.Id)
        {
            context.Error(ValidationCodes.MissingClass, "A class cannot be promoted from itself.", source);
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
        string reference
    )
    {
        if (!context.Assets.TryGet(layer.Sheet, out var descriptor))
        {
            return;
        }

        // A held layer can be one picture, such as a sword or a hat.
        if (
            descriptor?.Kind != AssetKind.SpriteSheet
            && !(layer.HeldAt != AnchorPoint.None && descriptor?.Kind == AssetKind.Texture)
        )
        {
            context.Error(
                ValidationCodes.InvalidLook,
                FormattableString.Invariant($"The {reference} asset '{layer.Sheet.Value:D}' must be a sprite sheet."),
                source
            );
        }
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
            if (context.Assets.TryGet(minimapPicture, out var minimapAsset) && minimapAsset.Kind != AssetKind.Texture)
            {
                context.Error(
                    ValidationCodes.InvalidDescriptor,
                    FormattableString.Invariant(
                        $"The minimap picture asset '{minimapPicture.Value:D}' must be a texture."
                    ),
                    source
                );
            }
        }

        if (definition.Environment.Weather is { } weather && !context.Definitions.Weathers.TryGet(weather, out _))
        {
            context.Error(ValidationCodes.InvalidDefinition, "The map names a weather that does not exist.", source);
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
                            $"The NPC placement references the NPC '{other.Npc.Value:D}', which does not exist in the NPC catalog."
                        ),
                        ValidationSources.NpcPlacement(definition.Id, placement.Position)
                    );
                }
            }

            if (!context.TryGetNpc(placement.Npc, out _))
            {
                context.Error(
                    ValidationCodes.MissingNpc,
                    FormattableString.Invariant(
                        $"The NPC placement references the NPC '{placement.Npc.Value:D}', which does not exist in the NPC catalog."
                    ),
                    ValidationSources.NpcPlacement(definition.Id, placement.Position)
                );
            }
        }

        if (definition.Death.Respawn is { } respawn && !context.TryGetMap(respawn.Map, out _))
        {
            context.Error(
                ValidationCodes.MissingMap,
                FormattableString.Invariant(
                    $"The respawn map '{respawn.Map.Value:D}' does not exist in the map catalog."
                ),
                ValidationSources.Map(definition.Id)
            );
        }

        foreach (var warp in definition.Warps)
        {
            if (!context.TryGetMap(warp.Target.Map, out _))
            {
                context.Error(
                    ValidationCodes.MissingMap,
                    FormattableString.Invariant(
                        $"The warp destination map '{warp.Target.Map.Value:D}' does not exist in the map catalog."
                    ),
                    ValidationSources.Warp(definition.Id, warp.From)
                );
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
        int paletteLength
    )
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
                    $"The {layerName} layer asset index {index} is outside the {paletteLength}-entry map asset palette."
                ),
                source
            );
        }
    }

    private static void ValidateAsset(ValidationContext context, AssetId id, string source, string reference)
    {
        if (!context.HasAsset(id))
        {
            context.Error(
                ValidationCodes.MissingAsset,
                FormattableString.Invariant(
                    $"The {reference} asset '{id.Value:D}' does not exist in the asset catalog."
                ),
                source
            );
        }
    }

    private static string Source<T>(string kind, ContentId<T> id) => ValidationSources.Definition(kind, id.Value);
}
