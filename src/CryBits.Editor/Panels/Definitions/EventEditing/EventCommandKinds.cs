using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>The kinds of command an event can hold.</summary>
internal sealed class EventCommandKinds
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

    public static bool IsCustomCommand(EventCommand command) =>
        !ContentVocabulary.BuiltIn.TryGetName(command.GetType(), out _);

    public static string GroupOf(string kind) =>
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

    /// <summary>The kinds the add menu offers: the built-in ones, then the game's own.</summary>
    public IReadOnlyList<string> Names { get; private set; } = BuiltInCommandKinds;

    public void Read(ContentVocabulary vocabulary)
    {
        var custom = new Dictionary<string, Type>(StringComparer.Ordinal);
        var kinds = new List<string>(BuiltInCommandKinds);
        foreach (var entry in vocabulary.Of<EventCommand>())
        {
            if (ContentVocabulary.BuiltIn.TryGetName(entry.Type, out _))
            {
                continue;
            }

            custom[entry.Name] = entry.Type;
            kinds.Add(entry.Name);
        }

        _customCommandTypes = custom;
        Names = kinds;
    }

    /// <summary>A new command of a kind, or none when the project has nothing for it to name.</summary>
    public EventCommand? Create(string kind, EventCatalogs catalogs, Func<string, string, LocalizationKey> write)
    {
        var command = kind switch
        {
            "Say" => new SayCommand(write("...", "text")),
            "Choices" => new ChoicesCommand(
                write("What will you do?", "question"),
                [new EventChoice(write("Yes", "choice"), [], []), new EventChoice(write("No", "choice"), [], [])]
            ),
            "Effects" => new EffectsCommand([
                new SetVariableEffect("self.done", VariableScope.Character, VariableOperation.Set, 1),
            ]),
            "If" => new IfCommand([new VariableCondition("self.done")], [], []),
            "Repeat" => new RepeatCommand([new BreakCommand()]),
            "Break" => new BreakCommand(),
            "Wait" => new WaitCommand(TickRate.DefaultHertz),
            "Notice" => new NoticeCommand(write("...", "notice")),
            "Open shop" => new ShopCommand(catalogs.Shops.IsEmpty ? default : catalogs.Shops[0]),
            "Open bank" => new BankCommand(catalogs.Banks.IsEmpty ? default : catalogs.Banks[0]),
            "Open crafting" => new CraftingCommand(catalogs.Stations.IsEmpty ? default : catalogs.Stations[0]),
            "Cutscene" => new CutsceneCommand(catalogs.Scenes.IsEmpty ? default : catalogs.Scenes[0]),
            "Walk" => new WalkCommand(default, Direction.Down, 2),
            "Face" => new FaceCommand(default, Direction.None),
            "Spawn NPC" => new SpawnNpcCommand(catalogs.Npcs.IsEmpty ? default : catalogs.Npcs[0], 1),
            "Remove NPC" => new RemoveNpcCommand(catalogs.Npcs.IsEmpty ? default : catalogs.Npcs[0]),
            "Hide NPC" => new HideNpcCommand(catalogs.Npcs.IsEmpty ? default : catalogs.Npcs[0], true),
            "Show NPC" => new HideNpcCommand(catalogs.Npcs.IsEmpty ? default : catalogs.Npcs[0], false),
            "Music" => new MusicCommand(AssetId.Empty),
            "Change look" => new LookCommand(catalogs.Looks.IsEmpty ? default : catalogs.Looks[0]),
            "Set title" => new TitleCommand(write("Hero", "title")),
            "Name colour" => new NameColorCommand(new LookTint(255, 215, 0)),
            "Give quest" => new QuestCommand(catalogs.Quests.IsEmpty ? default : catalogs.Quests[0], Finish: false),
            "Finish quest" => new QuestCommand(catalogs.Quests.IsEmpty ? default : catalogs.Quests[0], Finish: true),
            "Show effect" => new VisualCommand(
                catalogs.Visuals.IsEmpty ? default : catalogs.Visuals[0],
                AtEvent: true,
                default
            ),
            "Call" => new CallCommand(catalogs.Shared.IsEmpty ? default : catalogs.Shared[0]),
            "Sound" => new SoundCommand(catalogs.Sounds.IsEmpty ? AssetId.Empty : catalogs.Sounds[0]),
            var custom when _customCommandTypes.TryGetValue(custom, out var customType) => (EventCommand)
                RuleRows.Build(customType, []),
            _ => new EndCommand(),
        };
        return (
            command is SoundCommand { Sound.IsEmpty: true }
            || command is CallCommand && catalogs.Shared.IsEmpty
            || command is ShopCommand && catalogs.Shops.IsEmpty
            || command is BankCommand && catalogs.Banks.IsEmpty
            || command is CraftingCommand && catalogs.Stations.IsEmpty
            || command is CutsceneCommand && catalogs.Scenes.IsEmpty
            || command is VisualCommand && catalogs.Visuals.IsEmpty
            || command is LookCommand && catalogs.Looks.IsEmpty
            || command is QuestCommand && catalogs.Quests.IsEmpty
            || command is SpawnNpcCommand or RemoveNpcCommand or HideNpcCommand && catalogs.Npcs.IsEmpty
        )
            ? null
            : command;
    }
}
