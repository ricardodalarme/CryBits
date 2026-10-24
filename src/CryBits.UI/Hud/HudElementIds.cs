using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// The stable ids of the built-in HUD elements.
/// </summary>
/// <remarks>
/// A screen that binds the HUD by id declares the ids it needs. The constants here are the ones the
/// built-in <see cref="HudDocuments.Classic"/> document defines, so the default game screen can require
/// them without a string literal and a document revision cannot silently rename them.
/// </remarks>
public static class HudElementIds
{
    /// <summary>The root container every top-level element is parented to.</summary>
    public static readonly HudElementId Root = new("hud.root");

    /// <summary>The local player's name.</summary>
    public static readonly HudElementId PlayerName = new("hud.player-name");

    /// <summary>The localized "Level" caption beside the value.</summary>
    public static readonly HudElementId PlayerLevelCaption = new("hud.player-level-caption");

    /// <summary>The local player's level value.</summary>
    public static readonly HudElementId PlayerLevel = new("hud.player-level");

    /// <summary>The health bar.</summary>
    public static readonly HudElementId HealthBar = new("hud.health-bar");

    /// <summary>The mana bar.</summary>
    public static readonly HudElementId ManaBar = new("hud.mana-bar");

    /// <summary>The experience bar.</summary>
    public static readonly HudElementId ExperienceBar = new("hud.experience-bar");

    /// <summary>The hotbar slot strip.</summary>
    public static readonly HudElementId Hotbar = new("hud.hotbar");

    /// <summary>The chat panel container.</summary>
    public static readonly HudElementId ChatPanel = new("hud.chat-panel");

    /// <summary>The chat history text.</summary>
    public static readonly HudElementId ChatLog = new("hud.chat-log");

    /// <summary>The target name label.</summary>
    public static readonly HudElementId TargetName = new("hud.target-name");

    /// <summary>The inventory button.</summary>
    public static readonly HudElementId InventoryButton = new("hud.button.inventory");

    /// <summary>The settings button.</summary>
    public static readonly HudElementId SettingsButton = new("hud.button.settings");

    /// <summary>The death notice shown while the player is dead.</summary>
    public static readonly HudElementId DeathNotice = new("hud.death-notice");

    /// <summary>The ids the default game screen requires; each is resolved when the binder is built.</summary>
    public static readonly ImmutableArray<HudElementId> RequiredForGameScreen =
    [
        PlayerName,
        PlayerLevel,
        HealthBar,
        ManaBar,
        Hotbar,
        ChatLog,
    ];
}
