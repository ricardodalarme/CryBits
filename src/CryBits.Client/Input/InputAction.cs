using System.Collections.Immutable;

namespace CryBits.Client.Input;

/// <summary>
/// A named gameplay intent the player can express, independent of the device that expressed it.
/// </summary>
/// <remarks>
/// The name is what a binding file and the settings screen show. The engine's own actions are the
/// static values below; a game adds its own names through its client module, with a default key.
/// </remarks>
/// <param name="Name">The action's name.</param>
public readonly record struct InputAction(string Name)
{
    /// <summary>No action. A binding file never names this value.</summary>
    public static InputAction None { get; } = new(string.Empty);

    /// <summary>Hold to move up.</summary>
    public static InputAction MoveUp { get; } = new(nameof(MoveUp));

    /// <summary>Hold to move down.</summary>
    public static InputAction MoveDown { get; } = new(nameof(MoveDown));

    /// <summary>Hold to move left.</summary>
    public static InputAction MoveLeft { get; } = new(nameof(MoveLeft));

    /// <summary>Hold to move right.</summary>
    public static InputAction MoveRight { get; } = new(nameof(MoveRight));

    /// <summary>Hold to move at the run pace.</summary>
    public static InputAction Run { get; } = new(nameof(Run));

    /// <summary>Press to attack the current target.</summary>
    public static InputAction Attack { get; } = new(nameof(Attack));

    /// <summary>Press to interact with the tile in front of the character.</summary>
    public static InputAction Interact { get; } = new(nameof(Interact));

    /// <summary>Press to cycle the current target.</summary>
    public static InputAction TargetNext { get; } = new(nameof(TargetNext));

    /// <summary>Press to open the inventory.</summary>
    public static InputAction Inventory { get; } = new(nameof(Inventory));

    /// <summary>Press to open the chat input.</summary>
    public static InputAction Chat { get; } = new(nameof(Chat));

    /// <summary>Press to open the game menu.</summary>
    public static InputAction Menu { get; } = new(nameof(Menu));

    /// <summary>Press to toggle the debug overlay.</summary>
    public static InputAction ToggleDebug { get; } = new(nameof(ToggleDebug));

    /// <summary>Press the first hotbar binding.</summary>
    public static InputAction Hotbar1 { get; } = new(nameof(Hotbar1));

    /// <summary>Press the second hotbar binding.</summary>
    public static InputAction Hotbar2 { get; } = new(nameof(Hotbar2));

    /// <summary>Press the third hotbar binding.</summary>
    public static InputAction Hotbar3 { get; } = new(nameof(Hotbar3));

    /// <summary>Press the fourth hotbar binding.</summary>
    public static InputAction Hotbar4 { get; } = new(nameof(Hotbar4));

    /// <summary>Press the fifth hotbar binding.</summary>
    public static InputAction Hotbar5 { get; } = new(nameof(Hotbar5));

    /// <summary>Press the sixth hotbar binding.</summary>
    public static InputAction Hotbar6 { get; } = new(nameof(Hotbar6));

    /// <summary>Press the seventh hotbar binding.</summary>
    public static InputAction Hotbar7 { get; } = new(nameof(Hotbar7));

    /// <summary>Press the eighth hotbar binding.</summary>
    public static InputAction Hotbar8 { get; } = new(nameof(Hotbar8));

    /// <summary>Press the ninth hotbar binding.</summary>
    public static InputAction Hotbar9 { get; } = new(nameof(Hotbar9));

    /// <summary>Press the tenth hotbar binding, on the zero key.</summary>
    public static InputAction Hotbar0 { get; } = new(nameof(Hotbar0));

    /// <summary>Press to open or close the party window.</summary>
    public static InputAction Party { get; } = new(nameof(Party));

    /// <summary>Press to open or close the trade window.</summary>
    public static InputAction Trade { get; } = new(nameof(Trade));

    /// <summary>Press to open or close the settings window.</summary>
    public static InputAction Settings { get; } = new(nameof(Settings));

    /// <summary>Press to open or close the character window.</summary>
    public static InputAction Character { get; } = new(nameof(Character));

    /// <summary>Press to open or close the quest log.</summary>
    public static InputAction Quests { get; } = new(nameof(Quests));

    /// <summary>Press to silence or restore sound.</summary>
    public static InputAction Mute { get; } = new(nameof(Mute));

    /// <summary>Press to pick up a ground item.</summary>
    public static InputAction Pickup { get; } = new(nameof(Pickup));

    /// <summary>Press to drop one item from the selected inventory slot.</summary>
    public static InputAction DropItem { get; } = new(nameof(DropItem));

    /// <summary>Press to open or close the combat log.</summary>
    public static InputAction CombatLog { get; } = new(nameof(CombatLog));

    /// <summary>Press to open or close the spell book.</summary>
    public static InputAction Spells { get; } = new(nameof(Spells));

    /// <summary>Press to cycle the current target through the party, or the players near.</summary>
    public static InputAction TargetAlly { get; } = new(nameof(TargetAlly));

    /// <summary>Press to forget the current target.</summary>
    public static InputAction TargetClear { get; } = new(nameof(TargetClear));

    /// <summary>Press to open or close the map.</summary>
    public static InputAction Map { get; } = new(nameof(Map));

    /// <summary>Press to open or close the list of gestures.</summary>
    public static InputAction Emotes { get; } = new(nameof(Emotes));

    /// <summary>Press to look at the targeted player, or at one's own card.</summary>
    public static InputAction Profile { get; } = new(nameof(Profile));

    /// <summary>Press to put a link to the item under the pointer in the chat box.</summary>
    public static InputAction LinkItem { get; } = new(nameof(LinkItem));

    /// <summary>Press to open or close the recipes that need no crafting place.</summary>
    public static InputAction Crafting { get; } = new(nameof(Crafting));

    /// <summary>Whether this is <see cref="None"/>.</summary>
    public bool IsNone => Name.Length == 0;

    /// <summary>The action's name in binding files and settings.</summary>
    public override string ToString() => Name;
}

/// <summary>Stable groupings of the engine's <see cref="InputAction"/> values.</summary>
public static class InputActions
{
    /// <summary>Every built-in action except <see cref="InputAction.None"/>, in their original order.</summary>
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
