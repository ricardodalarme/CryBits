using System.Collections.Immutable;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Definitions.Events;

/// <summary>What starts an event page.</summary>
public enum EventTrigger : byte
{
    /// <summary>The player presses the talk key near it.</summary>
    Talk = 0,

    /// <summary>The player walks onto its area.</summary>
    Enter = 1,

    /// <summary>The player walks off its area.</summary>
    Leave = 2,

    /// <summary>Runs when a player arrives at the map, joining the game included.</summary>
    Arrive = 3,

    // Those below need no place on a map: they happen to a player wherever they are.

    /// <summary>The first time a new character plays.</summary>
    FirstLogin = 4,

    /// <summary>Every time a player joins the game.</summary>
    Login = 5,

    /// <summary>For each level a player gains.</summary>
    LevelUp = 6,

    /// <summary>When a player dies. It runs while they are dead.</summary>
    Death = 7,

    /// <summary>When a dead player is up again.</summary>
    Respawn = 8,

    /// <summary>When a player defeats a character; the page can name which.</summary>
    Kill = 9,

    /// <summary>When what a player wears changes; the page can name an item put on.</summary>
    Equipment = 10,

    /// <summary>When a player has more of an item than before; the page can name which.</summary>
    ItemGained = 11,

    /// <summary>When a player hands in a quest; the page can name which.</summary>
    QuestFinished = 12,

    /// <summary>When a variable the page names changes.</summary>
    VariableChanged = 13,

    /// <summary>When a player types the command the page names, such as <c>/home</c>.</summary>
    ChatCommand = 14,
}

/// <summary>Where an event picture is drawn compared with characters.</summary>
public enum EventLayer : byte
{
    /// <summary>Among the characters.</summary>
    Same = 0,

    /// <summary>Under the characters, such as a floor plate.</summary>
    Below = 1,

    /// <summary>Over the characters, such as an arch.</summary>
    Above = 2,
}

/// <summary>Something on a map that reacts to players: a chest, a gate, a trap, a sign.</summary>
/// <remarks>
/// The last page whose conditions hold is the active one, decided for each player, so two players can see
/// different pages at the same place. A map places an event as often as it likes; every placement keeps its
/// own <c>self.</c> variables.
/// </remarks>
[Definition("event", List = "events", Title = "Events")]
public sealed record EventDefinition : Definition<EventDefinition>
{
    /// <summary>The most pages an event can have.</summary>
    public const int MaxPages = 16;

    /// <summary>The most commands one page can hold, counting nested ones.</summary>
    public const int MaxCommands = 256;

    /// <summary>The deepest a choice or branch can nest.</summary>
    public const int MaxDepth = 8;

    /// <summary>The most choices one question can offer.</summary>
    public const int MaxChoices = 8;

    /// <summary>The most values a chat command can take.</summary>
    public const int MaxValues = 4;

    /// <summary>The longest name of a chat command or of one of its values.</summary>
    public const int MaxCommandName = 20;

    /// <summary>The longest a chat command can make a player wait.</summary>
    public const int MaxCooldownSeconds = 24 * 60 * 60;

    /// <summary>A variable key that starts with this belongs to one placement of the event.</summary>
    public const string SelfPrefix = "self.";

    /// <summary>The pages, weakest first.</summary>
    public ImmutableArray<EventPage> Pages
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>Whether only one player at a time can run it.</summary>
    public bool OneAtATime { get; init; }
}

/// <summary>One state of an event.</summary>
public sealed record EventPage
{
    /// <summary>What a player must meet to see this page; none means always.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>What starts the commands.</summary>
    public EventTrigger Trigger { get; init; }

    /// <summary>
    /// What the trigger is about: the identity of a character, item or quest, or the key of a variable.
    /// Empty means any of them.
    /// </summary>
    public string About { get; init; } = string.Empty;

    /// <summary>What <c>/help</c> says about a chat command; without it the command is not listed.</summary>
    public LocalizationKey Help { get; init; }

    /// <summary>
    /// The names of what is typed after a chat command, in order. Each is kept in the character's variable
    /// <c>arg.name</c> while the command runs; the last one takes the rest of the line.
    /// </summary>
    public ImmutableArray<string> Values
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>How long a player waits before using the chat command again.</summary>
    [Form(Unit = FormUnit.Seconds)]
    public int CooldownSeconds { get; init; }

    /// <summary>The texture drawn on each tile of the placement, or empty for nothing.</summary>
    [Form(Asset = AssetFamily.Image)]
    public AssetId Picture { get; init; } = AssetId.Empty;

    /// <summary>Whether characters cannot walk through it.</summary>
    public bool Blocks { get; init; }

    /// <summary>Whether the player stands still while the commands run, such as during a short scene.</summary>
    public bool HoldsPlayer { get; init; }

    /// <summary>Where the picture is drawn.</summary>
    public EventLayer Layer { get; init; }

    /// <summary>What happens, in order.</summary>
    public ImmutableArray<EventCommand> Commands
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];
}

/// <summary>One step of an event page.</summary>
public abstract record EventCommand;

/// <summary>Applies effects to the player, all together or not at all.</summary>
public sealed record EffectsCommand(ImmutableArray<Effect> Effects) : EventCommand
{
    /// <summary>The effects, never a default array.</summary>
    public ImmutableArray<Effect> Effects
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Effects);
}

/// <summary>Shows a line and waits for the player.</summary>
public sealed record SayCommand(LocalizationKey Text) : EventCommand;

/// <summary>Asks a question and runs the commands of the chosen answer.</summary>
public sealed record ChoicesCommand(LocalizationKey Text, ImmutableArray<EventChoice> Choices) : EventCommand
{
    /// <summary>The choices, never a default array.</summary>
    public ImmutableArray<EventChoice> Choices
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Choices);
}

/// <summary>One answer to a <see cref="ChoicesCommand"/>.</summary>
/// <param name="Text">What the player reads.</param>
/// <param name="Conditions">What the player must meet for it to be offered.</param>
/// <param name="Commands">What it does.</param>
public sealed record EventChoice(
    LocalizationKey Text,
    ImmutableArray<Condition> Conditions,
    ImmutableArray<EventCommand> Commands
)
{
    /// <summary>The conditions, never a default array.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Conditions);

    /// <summary>The commands, never a default array.</summary>
    public ImmutableArray<EventCommand> Commands
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Commands);
}

/// <summary>Runs one of two command lists.</summary>
public sealed record IfCommand(
    ImmutableArray<Condition> Conditions,
    ImmutableArray<EventCommand> Then,
    ImmutableArray<EventCommand> Else
) : EventCommand
{
    /// <summary>The conditions, never a default array.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Conditions);

    /// <summary>The then, never a default array.</summary>
    public ImmutableArray<EventCommand> Then
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Then);

    /// <summary>The else, never a default array.</summary>
    public ImmutableArray<EventCommand> Else
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Else);
}

/// <summary>Pauses the event for a number of ticks.</summary>
public sealed record WaitCommand(int Ticks) : EventCommand;

/// <summary>Stops the event.</summary>
public sealed record EndCommand : EventCommand;

/// <summary>Runs its commands over and over until a <see cref="BreakCommand"/> or the end of the event.</summary>
/// <param name="Commands">The commands repeated.</param>
public sealed record RepeatCommand(ImmutableArray<EventCommand> Commands) : EventCommand
{
    /// <summary>The commands, never a default array.</summary>
    public ImmutableArray<EventCommand> Commands
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Commands);
}

/// <summary>
/// Runs the commands of another event's first page here, so that what many events share is written once.
/// </summary>
/// <param name="Event">The shared event.</param>
public sealed record CallCommand(ContentId<EventDefinition> Event) : EventCommand;

/// <summary>Leaves the innermost <see cref="RepeatCommand"/>.</summary>
public sealed record BreakCommand : EventCommand;

/// <summary>Writes a line in the player's log without stopping the event.</summary>
/// <param name="Text">The line.</param>
public sealed record NoticeCommand(LocalizationKey Text) : EventCommand;

/// <summary>Plays a sound for the player without stopping the event.</summary>
/// <param name="Sound">A sound asset.</param>
public sealed record SoundCommand(AssetId Sound) : EventCommand;

/// <summary>Opens a shop for the player. The event goes on without waiting for the window to close.</summary>
/// <param name="Shop">The shop.</param>
public sealed record ShopCommand(ContentId<ShopDefinition> Shop) : EventCommand;

/// <summary>Opens a bank for the player where they stand, so a chest or a board can be a bank.</summary>
/// <param name="Bank">The bank.</param>
public sealed record BankCommand(ContentId<BankDefinition> Bank) : EventCommand;

/// <summary>Opens a crafting place for the player where they stand, so a book or a campfire can be one.</summary>
/// <param name="Station">The crafting place.</param>
public sealed record CraftingCommand(ContentId<CraftingStationDefinition> Station) : EventCommand;

/// <summary>
/// Walks the player, or the nearest NPC of one kind on the player's map, and waits until it arrives or
/// something stops it. An NPC stays where it was walked until the event ends.
/// </summary>
/// <param name="Npc">The kind of NPC, or empty for the player.</param>
/// <param name="Direction">Which way.</param>
/// <param name="Tiles">How far.</param>
public sealed record WalkCommand(ContentId<NpcDefinition> Npc, Direction Direction, int Tiles) : EventCommand
{
    /// <summary>The longest walk of one command.</summary>
    public const int MaxTiles = 32;
}

/// <summary>Turns the player, or the nearest NPC of one kind on the player's map.</summary>
/// <param name="Npc">The kind of NPC, or empty for the player.</param>
/// <param name="Direction">
/// Which way, or <see cref="Direction.None"/> to turn towards the other one: an NPC to the player, the player
/// to the event.
/// </param>
public sealed record FaceCommand(ContentId<NpcDefinition> Npc, Direction Direction = Direction.None) : EventCommand;

/// <summary>Changes the music the player hears, until they leave the map. The event goes on.</summary>
/// <param name="Music">A music asset, or empty for the map's own music again.</param>
public sealed record MusicCommand(AssetId Music = default) : EventCommand;

/// <summary>
/// Brings NPCs next to the event, for everyone, until this copy of the event has that many of the kind
/// alive. They stay until they are killed or removed, never come back by themselves, and are gone after a
/// server restart.
/// </summary>
/// <param name="Npc">The kind of NPC.</param>
/// <param name="Count">How many.</param>
public sealed record SpawnNpcCommand(ContentId<NpcDefinition> Npc, int Count = 1) : EventCommand
{
    /// <summary>The most one command brings.</summary>
    public const int MaxCount = 8;
}

/// <summary>Takes away, for everyone, the NPCs of one kind that events brought to the player's map.</summary>
/// <param name="Npc">The kind of NPC.</param>
public sealed record RemoveNpcCommand(ContentId<NpcDefinition> Npc) : EventCommand;

/// <summary>
/// Hides every NPC of one kind from this player, or shows them again. It is remembered with the character.
/// </summary>
/// <param name="Npc">The kind of NPC.</param>
/// <param name="Hidden">Whether it is hidden.</param>
public sealed record HideNpcCommand(ContentId<NpcDefinition> Npc, bool Hidden = true) : EventCommand;

/// <summary>
/// Gives the character another of the looks their class offers. A look of another class changes nothing.
/// </summary>
/// <param name="Look">The look.</param>
public sealed record LookCommand(ContentId<LookDefinition> Look) : EventCommand;

/// <summary>Sets the words shown under the character's name, or takes them away.</summary>
/// <param name="Title">The words, or an empty key for no title.</param>
public sealed record TitleCommand(LocalizationKey Title = default) : EventCommand
{
    /// <summary>The most characters of a title that are drawn.</summary>
    public const int MaxLength = 32;
}

/// <summary>Changes the colour of the character's name, for everyone who sees it.</summary>
/// <param name="Color">The colour, or <see langword="null"/> for the usual one. Its alpha is not used.</param>
public sealed record NameColorCommand(LookTint? Color) : EventCommand;

/// <summary>
/// Gives the character a quest they may take, or hands in one whose goals are met and pays its reward.
/// Otherwise nothing changes and the event goes on.
/// </summary>
/// <param name="Quest">The quest.</param>
/// <param name="Finish">Whether it is handed in instead of given.</param>
public sealed record QuestCommand(ContentId<QuestDefinition> Quest, bool Finish = false) : EventCommand;

/// <summary>
/// Plays a cutscene for the player, or their party, and goes on when everyone has seen or skipped it.
/// </summary>
/// <param name="Cutscene">The scene.</param>
/// <param name="EveryTime">Whether a character who has seen it watches it again; otherwise each one watches once.</param>
public sealed record CutsceneCommand(ContentId<CutsceneDefinition> Cutscene, bool EveryTime = false) : EventCommand;

/// <summary>Shows a visual effect at a place, for everyone who can see it. The event goes on.</summary>
/// <param name="Visual">The effect.</param>
/// <param name="AtEvent">Whether it plays on the event itself.</param>
/// <param name="Npc">Otherwise the kind of NPC it plays on, or empty for the player.</param>
public sealed record VisualCommand(
    ContentId<VisualEffectDefinition> Visual,
    bool AtEvent = false,
    ContentId<NpcDefinition> Npc = default
) : EventCommand;
