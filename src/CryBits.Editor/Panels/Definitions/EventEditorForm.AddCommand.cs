using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Ui.Controls;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    private static readonly string[] BuiltInCommandKinds =
    [
        "Say",
        "Choices",
        "Effects",
        "If",
        "Open shop",
        "Open bank",
        "Open crafting",
        "Cutscene",
        "Walk",
        "Face",
        "Spawn NPC",
        "Remove NPC",
        "Hide NPC",
        "Show NPC",
        "Show effect",
        "Change look",
        "Set title",
        "Name colour",
        "Give quest",
        "Finish quest",
        "Wait",
        "Notice",
        "Sound",
        "Music",
        "Repeat",
        "Break",
        "Call",
        "End",
    ];

    private Dictionary<string, Type> _customCommandTypes = [];

    /// <summary>The commands that can be added.</summary>
    public IReadOnlyList<string> CommandKinds { get; private set; } = BuiltInCommandKinds;

    private void RefreshCommandKinds()
    {
        var custom = new Dictionary<string, Type>(StringComparer.Ordinal);
        var kinds = new List<string>(BuiltInCommandKinds);
        foreach (var entry in _vocabulary.Of<EventCommand>())
        {
            if (ContentVocabulary.BuiltIn.TryGetName(entry.Type, out _))
            {
                continue;
            }

            custom[entry.Name] = entry.Type;
            kinds.Add(entry.Name);
        }

        _customCommandTypes = custom;
        CommandKinds = kinds;
        if (NewKindIndex >= CommandKinds.Count)
        {
            NewKindIndex = 0;
        }

        BuildAddCommandMenu();
        OnPropertyChanged(nameof(CommandKinds));
    }

    private static bool IsCustomCommand(EventCommand command) =>
        !ContentVocabulary.BuiltIn.TryGetName(command.GetType(), out _);

    private void AddLine()
    {
        if (Page is not { } page)
        {
            return;
        }

        var edits = new List<WorkspaceEdit>();
        var command = CommandKinds[NewKindIndex] switch
        {
            "Say" => new SayCommand(Write(default, "...", "text", edits)),
            "Choices" => new ChoicesCommand(
                Write(default, "What will you do?", "question", edits),
                [
                    new EventChoice(Write(default, "Yes", "choice", edits), [], []),
                    new EventChoice(Write(default, "No", "choice", edits), [], []),
                ]
            ),
            "Effects" => new EffectsCommand([
                new SetVariableEffect("self.done", VariableScope.Character, VariableOperation.Set, 1),
            ]),
            "If" => new IfCommand([new VariableCondition("self.done")], [], []),
            "Repeat" => new RepeatCommand([new BreakCommand()]),
            "Break" => new BreakCommand(),
            "Wait" => new WaitCommand(TickRate.DefaultHertz),
            "Notice" => new NoticeCommand(Write(default, "...", "notice", edits)),
            "Open shop" => new ShopCommand(_shops.IsEmpty ? default : _shops[0]),
            "Open bank" => new BankCommand(_banks.IsEmpty ? default : _banks[0]),
            "Open crafting" => new CraftingCommand(_stations.IsEmpty ? default : _stations[0]),
            "Cutscene" => new CutsceneCommand(_scenes.IsEmpty ? default : _scenes[0]),
            "Walk" => new WalkCommand(default, Direction.Down, 2),
            "Face" => new FaceCommand(default, Direction.None),
            "Spawn NPC" => new SpawnNpcCommand(FirstNpc, 1),
            "Remove NPC" => new RemoveNpcCommand(FirstNpc),
            "Hide NPC" => new HideNpcCommand(FirstNpc, true),
            "Show NPC" => new HideNpcCommand(FirstNpc, false),
            "Music" => new MusicCommand(AssetId.Empty),
            "Change look" => new LookCommand(_looks.IsEmpty ? default : _looks[0]),
            "Set title" => new TitleCommand(Write(default, "Hero", "title", edits)),
            "Name colour" => new NameColorCommand(new LookTint(255, 215, 0)),
            "Give quest" => new QuestCommand(_quests.IsEmpty ? default : _quests[0], Finish: false),
            "Finish quest" => new QuestCommand(_quests.IsEmpty ? default : _quests[0], Finish: true),
            "Show effect" => new VisualCommand(_visuals.IsEmpty ? default : _visuals[0], AtEvent: true, default),
            "Call" => new CallCommand(_shared.IsEmpty ? default : _shared[0]),
            "Sound" => new SoundCommand(_sounds.IsEmpty ? AssetId.Empty : _sounds[0]),
            var kind when _customCommandTypes.TryGetValue(kind, out var customType) => (EventCommand)
                RuleRows.Build(customType, []),
            _ => new EndCommand(),
        };
        if (
            command is SoundCommand { Sound.IsEmpty: true }
            || (command is CallCommand && _shared.IsEmpty)
            || (command is ShopCommand && _shops.IsEmpty)
            || (command is BankCommand && _banks.IsEmpty)
            || (command is CraftingCommand && _stations.IsEmpty)
            || (command is CutsceneCommand && _scenes.IsEmpty)
            || (command is VisualCommand && _visuals.IsEmpty)
            || (command is LookCommand && _looks.IsEmpty)
            || (command is QuestCommand && _quests.IsEmpty)
            || (command is SpawnNpcCommand or RemoveNpcCommand or HideNpcCommand && _npcs.IsEmpty)
        )
        {
            return;
        }

        var (block, index) = Line switch
        {
            null => (ImmutableArray<EventBlockStep>.Empty, EventCommandTree.Block(page.Commands, []).Length),
            { IsHeader: true } header => (header.Block, EventCommandTree.Block(page.Commands, header.Block).Length),
            var line => (line.Block, line.Index + 1),
        };
        Commands(
            EventCommandTree.Change(page.Commands, block, list => list.Insert(index, command)),
            block,
            index,
            edits
        );
    }

    /// <summary>The kinds of command that can be added, grouped.</summary>
    internal AddMenuViewModel? AddCommandMenu
    {
        get;
        private set => SetProperty(ref field, value);
    }

    private void BuildAddCommandMenu() =>
        AddCommandMenu = new AddMenuViewModel(
            "+ Command",
            "Add command",
            CommandKinds.Select(
                (kind, index) =>
                    (
                        GroupOf(kind),
                        kind,
                        (Action)(
                            () =>
                            {
                                NewKindIndex = index;
                                AddLineCommand.Execute(null);
                            }
                        )
                    )
            )
        );

    private static string GroupOf(string kind) =>
        kind switch
        {
            "Say" or "Choices" or "Notice" => "Talk",
            "If" or "Repeat" or "Break" or "Wait" or "Call" or "End" => "Flow",
            "Effects" or "Give quest" or "Finish quest" or "Change look" or "Set title" or "Name colour" => "Player",
            "Open shop" or "Open bank" or "Open crafting" => "Windows",
            "Walk" or "Face" or "Spawn NPC" or "Remove NPC" or "Hide NPC" or "Show NPC" or "Show effect" => "World",
            "Cutscene" or "Sound" or "Music" => "Scene",
            _ => "Other",
        };
}
