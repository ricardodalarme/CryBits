using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>Checks map events and the places maps put them.</summary>
internal static class EventRules
{
    internal static void Validate(ValidationContext context)
    {
        foreach (var definition in context.Definitions.Events.All)
        {
            var source = ValidationSources.Definition("event", definition.Id.Value);
            void Fail(string message) => context.Error(ValidationCodes.InvalidEvent, message, source);

            if (definition.Pages.Length is 0 or > EventDefinition.MaxPages)
            {
                Fail(FormattableString.Invariant($"An event needs 1 to {EventDefinition.MaxPages} pages."));
            }

            for (var index = 0; index < definition.Pages.Length; index++)
            {
                var page = definition.Pages[index];
                var path = FormattableString.Invariant($"pages[{index}]");
                ConditionRules.Validate(context, page.Conditions, source, path + ".conditions");
                if (
                    !page.Picture.IsEmpty
                    && (!context.Snapshot.Assets.TryGet(page.Picture, out var asset) || asset.Kind != AssetKind.Texture)
                )
                {
                    Fail($"The field '{path}.picture' must name a texture in assets.json.");
                }

                if (AboutProblem(context, page) is { } problem)
                {
                    Fail($"The field '{path}.about' {problem}");
                }

                Command(page, path, Fail);
                SharedRewards(context, definition, index, source);
                if (Endless(Inline(context, page.Commands, EventProgram.MaxCallDepth), page.HoldsPlayer))
                {
                    context.Warning(
                        ValidationCodes.EndlessScene,
                        FormattableString.Invariant(
                            $"'{path}' holds the player in a repeat with no way out. Add a 'Break' or 'End' inside it, or the server ends the event after two minutes."
                        ),
                        source
                    );
                }

                var count = 0;
                Commands(context, page.Commands, source, path + ".commands", 0, ref count);
                if (count > EventDefinition.MaxCommands)
                {
                    Fail(
                        FormattableString.Invariant(
                            $"The page '{path}' has more than {EventDefinition.MaxCommands} commands."
                        )
                    );
                }
            }
        }

        var names = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var definition in context.Definitions.Events.All)
        {
            foreach (var page in definition.Pages)
            {
                if (
                    page.Trigger == EventTrigger.ChatCommand
                    && !names.TryAdd(page.About, definition.Id.Value)
                    && names[page.About] != definition.Id.Value
                )
                {
                    context.Error(
                        ValidationCodes.InvalidEvent,
                        $"Another event already has the command '/{page.About}'.",
                        ValidationSources.Definition("event", definition.Id.Value)
                    );
                }
            }
        }

        var keys = new HashSet<Guid>();
        foreach (var map in context.Maps.All)
        {
            var source = ValidationSources.Map(map.Definition.Id);
            var events = map.Definition.Events;
            if (events.Length > EventPlacement.MaxPerMap)
            {
                context.Error(
                    ValidationCodes.InvalidEvent,
                    FormattableString.Invariant($"A map holds at most {EventPlacement.MaxPerMap} events."),
                    source
                );
            }

            foreach (var placement in events)
            {
                if (!keys.Add(placement.Key))
                {
                    context.Error(
                        ValidationCodes.InvalidEvent,
                        FormattableString.Invariant(
                            $"Two events share the key '{placement.Key:D}'. Give each copy its own, or they share memory."
                        ),
                        source
                    );
                }

                if (!context.Definitions.Events.TryGet(placement.Event, out _))
                {
                    context.Error(
                        ValidationCodes.InvalidEvent,
                        FormattableString.Invariant(
                            $"The map places the event '{placement.Event.Value:D}', which does not exist."
                        ),
                        source
                    );
                }

                if (!map.Definition.Contains(placement.Position))
                {
                    context.Error(
                        ValidationCodes.InvalidEvent,
                        FormattableString.Invariant(
                            $"An event at {placement.Position.X},{placement.Position.Y} is outside the map."
                        ),
                        source
                    );
                }
            }
        }
    }

    // A repeat nothing inside can leave, which keeps the player still: any on a held page, and elsewhere one
    // that walks them.
    private static bool Endless(ImmutableArray<EventCommand> commands, bool held) =>
        commands.Any(command =>
            command switch
            {
                RepeatCommand loop => (!Leaves(loop.Commands, inner: false) && (held || WalksPlayer(loop.Commands)))
                    || Endless(loop.Commands, held),
                IfCommand branch => Endless(branch.Then, held) || Endless(branch.Else, held),
                ChoicesCommand question => question.Choices.Any(choice => Endless(choice.Commands, held)),
                _ => false,
            }
        );

    private static bool WalksPlayer(ImmutableArray<EventCommand> commands) =>
        !commands.IsDefault
        && commands.Any(static command =>
            command switch
            {
                WalkCommand walk => walk.Npc.IsEmpty,
                IfCommand branch => WalksPlayer(branch.Then) || WalksPlayer(branch.Else),
                ChoicesCommand question => question.Choices.Any(static choice => WalksPlayer(choice.Commands)),
                RepeatCommand loop => WalksPlayer(loop.Commands),
                _ => false,
            }
        );

    // A break inside a repeat of its own only leaves that one; an end leaves everything.
    private static bool Leaves(ImmutableArray<EventCommand> commands, bool inner) =>
        !commands.IsDefault
        && commands.Any(command =>
            command switch
            {
                EndCommand => true,
                BreakCommand => !inner,
                IfCommand branch => Leaves(branch.Then, inner) || Leaves(branch.Else, inner),
                ChoicesCommand question => question.Choices.Any(choice => Leaves(choice.Commands, inner)),
                RepeatCommand loop => Leaves(loop.Commands, inner: true),
                _ => false,
            }
        );

    // A reward for one player only, marked taken by a world variable a page reads, is safe only when the
    // page's first effects give it and set the variable together: only those are checked against the pages.
    private static void SharedRewards(ValidationContext context, EventDefinition definition, int page, string source)
    {
        var read = new HashSet<string>(StringComparer.Ordinal);
        foreach (var other in definition.Pages)
        {
            WorldKeys(other.Conditions, read);
        }

        // A called event's commands pay as if they were written here.
        var commands = Inline(context, definition.Pages[page].Commands, EventProgram.MaxCallDepth);
        var marked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var effects in AllEffects(commands))
        {
            marked.UnionWith(Switches(effects, read));
        }

        if (marked.Count == 0)
        {
            return;
        }

        var unsafeReward = false;
        Walk(commands, spent: false);
        if (unsafeReward)
        {
            context.Warning(
                ValidationCodes.UnsafeSharedReward,
                FormattableString.Invariant(
                    $"Two players can both get the reward of 'pages[{page}]'. Give it in the page's first effects command, together with the variable that marks it taken."
                ),
                source
            );
        }

        bool Walk(ImmutableArray<EventCommand> list, bool spent)
        {
            foreach (var command in list.IsDefault ? [] : list)
            {
                switch (command)
                {
                    case EffectsCommand effects:
                        if (
                            effects.Effects.Any(static effect =>
                                effect is GiveItemEffect or GiveExperienceEffect or GiveStatPointsEffect
                            ) && (spent || !Switches(effects, read).Any())
                        )
                        {
                            unsafeReward = true;
                        }

                        spent = true;
                        break;
                    case IfCommand branch:
                        var then = Walk(branch.Then, spent);
                        spent = Walk(branch.Else, spent) || then;
                        break;
                    case ChoicesCommand question:
                        var chosen = spent;
                        foreach (var choice in question.Choices)
                        {
                            chosen |= Walk(choice.Commands, spent);
                        }

                        spent = chosen;
                        break;
                    case RepeatCommand loop:
                        spent = Walk(loop.Commands, spent);
                        break;
                }
            }

            return spent;
        }
    }

    private static ImmutableArray<EventCommand> Inline(
        ValidationContext context,
        ImmutableArray<EventCommand> commands,
        int calls
    ) =>
        [
            .. (commands.IsDefault ? [] : commands).SelectMany(command =>
                command switch
                {
                    CallCommand call
                        when calls > 0
                            && context.Definitions.Events.TryGet(call.Event, out var shared)
                            && shared.Pages.Length > 0 => Inline(context, shared.Pages[0].Commands, calls - 1),
                    IfCommand branch =>
                    [
                        branch with
                        {
                            Then = Inline(context, branch.Then, calls),
                            Else = Inline(context, branch.Else, calls),
                        },
                    ],
                    ChoicesCommand question =>
                    [
                        question with
                        {
                            Choices =
                            [
                                .. question.Choices.Select(choice =>
                                    choice with
                                    {
                                        Commands = Inline(context, choice.Commands, calls),
                                    }
                                ),
                            ],
                        },
                    ],
                    RepeatCommand loop => [loop with { Commands = Inline(context, loop.Commands, calls) }],
                    _ => [command],
                }
            ),
        ];

    private static IEnumerable<string> Switches(EffectsCommand command, HashSet<string> read) =>
        command
            .Effects.OfType<SetVariableEffect>()
            .Where(effect => effect.Scope == VariableScope.World && read.Contains(effect.Key))
            .Select(static effect => effect.Key);

    private static IEnumerable<EffectsCommand> AllEffects(ImmutableArray<EventCommand> commands)
    {
        foreach (var command in commands.IsDefault ? [] : commands)
        {
            var inner = command switch
            {
                IfCommand branch => AllEffects(branch.Then).Concat(AllEffects(branch.Else)),
                ChoicesCommand question => question.Choices.SelectMany(static choice => AllEffects(choice.Commands)),
                RepeatCommand loop => AllEffects(loop.Commands),
                EffectsCommand effects => [effects],
                _ => [],
            };

            foreach (var effects in inner)
            {
                yield return effects;
            }
        }
    }

    private static void WorldKeys(ImmutableArray<Condition> conditions, HashSet<string> keys)
    {
        foreach (var condition in conditions.IsDefault ? [] : conditions)
        {
            switch (condition)
            {
                case VariableCondition variable when variable.Scope == VariableScope.World:
                    keys.Add(variable.Key);
                    break;
                case AllCondition all:
                    WorldKeys(all.Conditions, keys);
                    break;
                case AnyCondition any:
                    WorldKeys(any.Conditions, keys);
                    break;
                case NoneCondition none:
                    WorldKeys(none.Conditions, keys);
                    break;
            }
        }
    }

    private static bool CallsTooDeep(ValidationContext context, CallCommand call, int left) =>
        left == 0
        || (
            context.Definitions.Events.TryGet(call.Event, out var shared)
            && shared.Pages.Length > 0
            && Calls(shared.Pages[0].Commands).Any(inner => CallsTooDeep(context, inner, left - 1))
        );

    private static IEnumerable<CallCommand> Calls(ImmutableArray<EventCommand> commands) =>
        (commands.IsDefault ? [] : commands).SelectMany(static command =>
            command switch
            {
                CallCommand call => [call],
                IfCommand branch => Calls(branch.Then).Concat(Calls(branch.Else)),
                ChoicesCommand question => question.Choices.SelectMany(static choice => Calls(choice.Commands)),
                RepeatCommand loop => Calls(loop.Commands),
                _ => [],
            }
        );

    private static void Commands(
        ValidationContext context,
        ImmutableArray<EventCommand> commands,
        string source,
        string field,
        int depth,
        ref int count
    )
    {
        if (depth > EventDefinition.MaxDepth)
        {
            context.Error(
                ValidationCodes.InvalidEvent,
                FormattableString.Invariant($"Commands nest more than {EventDefinition.MaxDepth} deep at '{field}'."),
                source
            );
            return;
        }

        for (var index = 0; index < commands.Length; index++)
        {
            count++;
            var path = FormattableString.Invariant($"{field}[{index}]");
            void Fail(string problem) =>
                context.Error(ValidationCodes.InvalidEvent, $"The command at '{path}' {problem}", source);

            foreach (var problem in ModuleReferences.ProblemsOf(commands[index]))
            {
                Fail(problem);
            }

            switch (commands[index])
            {
                case EffectsCommand effects:
                    if (effects.Effects.Length is 0 or > EffectLimits.MaxEffectsPerItem)
                    {
                        Fail(FormattableString.Invariant($"needs 1 to {EffectLimits.MaxEffectsPerItem} effects."));
                    }

                    for (var effect = 0; effect < effects.Effects.Length; effect++)
                    {
                        EffectRules.ValidateEffect(
                            context,
                            effects.Effects[effect],
                            source,
                            FormattableString.Invariant($"{path}.effects[{effect}]")
                        );
                        if (effects.Effects[effect].DelayTicks != 0 || effects.Effects[effect].RepeatCount != 0)
                        {
                            Fail("delays or repeats an effect; use a wait command instead.");
                        }
                    }

                    break;
                case ChoicesCommand question:
                    if (question.Choices.Length is 0 or > EventDefinition.MaxChoices)
                    {
                        Fail(FormattableString.Invariant($"needs 1 to {EventDefinition.MaxChoices} choices."));
                    }

                    for (var choice = 0; choice < question.Choices.Length; choice++)
                    {
                        var at = FormattableString.Invariant($"{path}.choices[{choice}]");
                        ConditionRules.Validate(
                            context,
                            question.Choices[choice].Conditions,
                            source,
                            at + ".conditions"
                        );
                        Commands(
                            context,
                            question.Choices[choice].Commands,
                            source,
                            at + ".commands",
                            depth + 1,
                            ref count
                        );
                    }

                    break;
                case IfCommand branch:
                    ConditionRules.Validate(context, branch.Conditions, source, path + ".conditions");
                    Commands(context, branch.Then, source, path + ".then", depth + 1, ref count);
                    Commands(context, branch.Else, source, path + ".else", depth + 1, ref count);
                    break;
                case CallCommand call when !context.Definitions.Events.TryGet(call.Event, out _):
                    Fail("calls an event that does not exist.");
                    break;
                case CallCommand call when CallsTooDeep(context, call, EventProgram.MaxCallDepth):
                    Fail(
                        FormattableString.Invariant(
                            $"calls events more than {EventProgram.MaxCallDepth} deep, or in a circle."
                        )
                    );
                    break;
                case RepeatCommand { Commands.IsDefaultOrEmpty: true }:
                    Fail("repeats nothing.");
                    break;
                case RepeatCommand loop:
                    Commands(context, loop.Commands, source, path + ".commands", depth + 1, ref count);
                    break;
                case SoundCommand sound
                    when !context.Snapshot.Assets.TryGet(sound.Sound, out var asset) || asset.Kind != AssetKind.Sound:
                    Fail("plays something that is not a sound asset.");
                    break;
                case MusicCommand music
                    when !music.Music.IsEmpty
                        && (
                            !context.Snapshot.Assets.TryGet(music.Music, out var track) || track.Kind != AssetKind.Music
                        ):
                    Fail("plays music that is not a music asset.");
                    break;
                case VisualCommand visual when !context.Definitions.VisualEffects.TryGet(visual.Visual, out _):
                    Fail("shows a visual effect that does not exist.");
                    break;
                case VisualCommand visual
                    when !visual.Npc.IsEmpty && !context.Definitions.Npcs.TryGet(visual.Npc, out _):
                    Fail("shows an effect on an NPC that does not exist.");
                    break;
                case SpawnNpcCommand spawn when !context.Definitions.Npcs.TryGet(spawn.Npc, out _):
                    Fail("brings an NPC that does not exist. Pick one of the game's NPCs.");
                    break;
                case SpawnNpcCommand spawn when spawn.Count is < 1 or > SpawnNpcCommand.MaxCount:
                    Fail(FormattableString.Invariant($"brings 1 to {SpawnNpcCommand.MaxCount} NPCs."));
                    break;
                case RemoveNpcCommand remove when !context.Definitions.Npcs.TryGet(remove.Npc, out _):
                    Fail("removes an NPC that does not exist.");
                    break;
                case HideNpcCommand hide when !context.Definitions.Npcs.TryGet(hide.Npc, out _):
                    Fail("hides or shows an NPC that does not exist.");
                    break;
                case LookCommand look when !Offered(context, look.Look):
                    Fail("gives a look that no class offers. Pick one of a class's looks.");
                    break;
                case TitleCommand title when !title.Title.IsEmpty && !context.Localization.HasKey(title.Title):
                    Fail("gives a title that has no text.");
                    break;
                case TitleCommand title when System.Text.Encoding.UTF8.GetByteCount(title.Title.Value ?? "") > 64:
                    Fail("gives a title whose key is longer than 64 characters.");
                    break;
                case TitleCommand title when IsTooLong(context, title):
                    context.Warning(
                        ValidationCodes.LongTitle,
                        FormattableString.Invariant(
                            $"The title at '{path}' is longer than {TitleCommand.MaxLength} characters and is cut when drawn."
                        ),
                        source
                    );
                    break;
                case QuestCommand quest when !context.Definitions.Get<QuestDefinition>().TryGet(quest.Quest, out _):
                    Fail("gives or finishes a quest that does not exist.");
                    break;
                case CutsceneCommand scene
                    when !context.Definitions.Get<CutsceneDefinition>().TryGet(scene.Cutscene, out _):
                    Fail("plays a cutscene that does not exist. Pick one of the game's cutscenes.");
                    break;
                case ShopCommand shop when !context.Definitions.Shops.TryGet(shop.Shop, out _):
                    Fail("opens a shop that does not exist. Pick one of the game's shops.");
                    break;
                case CraftingCommand craft when !context.Definitions.CraftingStations.TryGet(craft.Station, out _):
                    Fail("opens a crafting place that does not exist. Pick one of the game's crafting places.");
                    break;
                case BankCommand bank when !context.Definitions.Banks.TryGet(bank.Bank, out _):
                    Fail("opens a bank that does not exist. Pick one of the game's banks.");
                    break;
                case WalkCommand walk when !walk.Npc.IsEmpty && !context.Definitions.Npcs.TryGet(walk.Npc, out _):
                    Fail("walks an NPC that does not exist.");
                    break;
                case WalkCommand walk
                    when walk.Tiles is < 1 or > WalkCommand.MaxTiles
                        || walk.Direction is Direction.None or > Direction.Left:
                    Fail(
                        FormattableString.Invariant(
                            $"walks up, down, left or right for 1 to {WalkCommand.MaxTiles} tiles."
                        )
                    );
                    break;
                case FaceCommand face when !face.Npc.IsEmpty && !context.Definitions.Npcs.TryGet(face.Npc, out _):
                    Fail("turns an NPC that does not exist.");
                    break;
                case WaitCommand wait when wait.Ticks is < 1 or > 18000:
                    Fail("waits for 1 to 18000 ticks.");
                    break;
            }
        }
    }

    private static bool IsCommandName(string name) =>
        name.Length is > 0 and <= EventDefinition.MaxCommandName
        && name.All(static one => one is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_');

    private static void Command(EventPage page, string path, Action<string> fail)
    {
        if (page.Trigger != EventTrigger.ChatCommand)
        {
            return;
        }

        if (
            page.Values.Length > EventDefinition.MaxValues
            || !page.Values.All(IsCommandName)
            || page.Values.Distinct(StringComparer.Ordinal).Count() != page.Values.Length
        )
        {
            fail(
                FormattableString.Invariant(
                    $"The field '{path}.values' takes up to {EventDefinition.MaxValues} different names of small letters, digits and '_'."
                )
            );
        }

        if (page.CooldownSeconds is < 0 or > EventDefinition.MaxCooldownSeconds)
        {
            fail($"The field '{path}.cooldownSeconds' must be from 0 to a day.");
        }
    }

    private static string? AboutProblem(ValidationContext context, EventPage page)
    {
        var about = page.About;
        if (page.Trigger == EventTrigger.ChatCommand)
        {
            return IsCommandName(about) && about != "help"
                ? null
                : "must be the command without '/': small letters, digits and '_', and not 'help'.";
        }

        if (page.Trigger == EventTrigger.VariableChanged)
        {
            return VariableDefinition.IsValidKey(about) ? null : "must name the variable to watch.";
        }

        if (about.Length == 0)
        {
            return null;
        }

        var definitions = context.Definitions;
        var found =
            Guid.TryParse(about, out var id)
            && page.Trigger switch
            {
                EventTrigger.Kill => definitions.Npcs.TryGet(new(id), out _),
                EventTrigger.Equipment or EventTrigger.ItemGained => definitions.Items.TryGet(new(id), out _),
                EventTrigger.QuestFinished => definitions.Quests.TryGet(new(id), out _),
                _ => false,
            };

        return found ? null : "names nothing this trigger can be about.";
    }

    private static bool IsTooLong(ValidationContext context, TitleCommand command)
    {
        foreach (var locale in context.Localization.SortedLocales)
        {
            if (
                context.Localization.Locales[locale].Entries.TryGetValue(command.Title, out var text)
                && text.Length > TitleCommand.MaxLength
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool Offered(ValidationContext context, ContentId<LookDefinition> look)
    {
        foreach (var owner in context.Definitions.Classes.All)
        {
            if (owner.TryGetLook(look.Value, out _))
            {
                return true;
            }
        }

        return false;
    }
}
