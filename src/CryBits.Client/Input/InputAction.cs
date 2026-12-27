using System.Collections.Immutable;

namespace CryBits.Client.Input;

/// <summary>
/// A gameplay intent the player can express, independent of the device that expressed it.
/// </summary>
/// <remarks>
/// The numeric values are part of the binding-file contract and must never be renumbered. A binding
/// file names these values, so a saved configuration keeps working across releases.
/// </remarks>
public enum InputAction : byte
{
    /// <summary>No action. A binding file never names this value.</summary>
    None = 0,

    /// <summary>Hold to move up.</summary>
    MoveUp = 1,

    /// <summary>Hold to move down.</summary>
    MoveDown = 2,

    /// <summary>Hold to move left.</summary>
    MoveLeft = 3,

    /// <summary>Hold to move right.</summary>
    MoveRight = 4,

    /// <summary>Hold to move at the run pace.</summary>
    Run = 5,

    /// <summary>Press to attack the current target.</summary>
    Attack = 6,

    /// <summary>Press to interact with the tile in front of the character.</summary>
    Interact = 7,

    /// <summary>Press to cycle the current target.</summary>
    TargetNext = 8,

    /// <summary>Press to open the inventory.</summary>
    Inventory = 9,

    /// <summary>Press to open the chat input.</summary>
    Chat = 10,

    /// <summary>Press to open the game menu.</summary>
    Menu = 11,

    /// <summary>Press to toggle the debug overlay.</summary>
    ToggleDebug = 12,

    /// <summary>Press the first hotbar binding.</summary>
    Hotbar1 = 13,

    /// <summary>Press the second hotbar binding.</summary>
    Hotbar2 = 14,

    /// <summary>Press the third hotbar binding.</summary>
    Hotbar3 = 15,

    /// <summary>Press the fourth hotbar binding.</summary>
    Hotbar4 = 16,

    /// <summary>Press the fifth hotbar binding.</summary>
    Hotbar5 = 17,

    /// <summary>Press the sixth hotbar binding.</summary>
    Hotbar6 = 18,

    /// <summary>Press the seventh hotbar binding.</summary>
    Hotbar7 = 19,

    /// <summary>Press the eighth hotbar binding.</summary>
    Hotbar8 = 20,

    /// <summary>Press the ninth hotbar binding.</summary>
    Hotbar9 = 21,

    /// <summary>Press the tenth hotbar binding, on the zero key.</summary>
    Hotbar0 = 22,

    /// <summary>Press to open or close the party window.</summary>
    Party = 23,

    /// <summary>Press to open or close the trade window.</summary>
    Trade = 24,

    /// <summary>Press to open or close the settings window.</summary>
    Settings = 25,

    /// <summary>Press to open or close the character window.</summary>
    Character = 28,

    /// <summary>Press to open or close the quest log.</summary>
    Quests = 29,

    /// <summary>Press to silence or restore sound.</summary>
    Mute = 30,

    /// <summary>Press to pick up a ground item.</summary>
    Pickup = 31,

    /// <summary>Press to drop one item from the selected inventory slot.</summary>
    DropItem = 32,

    /// <summary>Press to open or close the combat log.</summary>
    CombatLog = 33,

    /// <summary>Press to open or close the spell book.</summary>
    Spells = 34,

    /// <summary>Press to cycle the current target through the party, or the players near.</summary>
    TargetAlly = 35,

    /// <summary>Press to forget the current target.</summary>
    TargetClear = 36,

    /// <summary>Press to open or close the map.</summary>
    Map = 37,

    /// <summary>Press to open or close the list of gestures.</summary>
    Emotes = 38,

    /// <summary>Press to look at the targeted player, or at one's own card.</summary>
    Profile = 39,

    /// <summary>Press to put a link to the item under the pointer in the chat box.</summary>
    LinkItem = 40,

    /// <summary>Press to open or close the recipes that need no crafting place.</summary>
    Crafting = 41,
}

/// <summary>Stable groupings of <see cref="InputAction"/> values.</summary>
public static class InputActions
{
    /// <summary>Every defined action except <see cref="InputAction.None"/>, in enum order.</summary>
    public static ImmutableArray<InputAction> All { get; } =
    [
        InputAction.MoveUp,
        InputAction.MoveDown,
        InputAction.MoveLeft,
        InputAction.MoveRight,
        InputAction.Run,
        InputAction.Attack,
        InputAction.Interact,
        InputAction.TargetNext,
        InputAction.Inventory,
        InputAction.Chat,
        InputAction.Menu,
        InputAction.ToggleDebug,
        InputAction.Hotbar1,
        InputAction.Hotbar2,
        InputAction.Hotbar3,
        InputAction.Hotbar4,
        InputAction.Hotbar5,
        InputAction.Hotbar6,
        InputAction.Hotbar7,
        InputAction.Hotbar8,
        InputAction.Hotbar9,
        InputAction.Hotbar0,
        InputAction.Party,
        InputAction.Trade,
        InputAction.Settings,
        InputAction.Character,
        InputAction.Quests,
        InputAction.Mute,
        InputAction.Pickup,
        InputAction.DropItem,
        InputAction.CombatLog,
        InputAction.Spells,
        InputAction.TargetAlly,
        InputAction.TargetClear,
        InputAction.Map,
        InputAction.Emotes,
        InputAction.Profile,
        InputAction.LinkItem,
        InputAction.Crafting,
    ];

    /// <summary>The hotbar bindings in slot order; index zero is <see cref="InputAction.Hotbar1"/>.</summary>
    public static ImmutableArray<InputAction> Hotbar { get; } =
    [
        InputAction.Hotbar1,
        InputAction.Hotbar2,
        InputAction.Hotbar3,
        InputAction.Hotbar4,
        InputAction.Hotbar5,
        InputAction.Hotbar6,
        InputAction.Hotbar7,
        InputAction.Hotbar8,
        InputAction.Hotbar9,
        InputAction.Hotbar0,
    ];
}
