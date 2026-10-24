namespace CryBits.UI.Hud;

/// <summary>
/// The typed runtime value an element displays.
/// </summary>
/// <remarks>
/// <para>
/// The binding is an enum, not a string path. A document authored against one revision keeps a stable
/// meaning, a typo is a compile error in code that builds documents, and the binder can assert at startup
/// that every value a screen needs has an element.
/// </para>
/// <para>
/// Values are stable and only appended.
/// </para>
/// </remarks>
public enum HudBindingKind : byte
{
    /// <summary>No runtime value; the element draws its static text, image, or child layout.</summary>
    None = 0,

    /// <summary>The local player's name.</summary>
    PlayerName = 1,

    /// <summary>The local player's level.</summary>
    PlayerLevel = 2,

    /// <summary>The local player's health bar and its value text.</summary>
    Health = 3,

    /// <summary>The local player's mana bar and its value text.</summary>
    Mana = 4,

    /// <summary>The local player's experience bar.</summary>
    Experience = 5,

    /// <summary>The hotbar slots; a slot index of <c>-1</c> renders every slot as text.</summary>
    Hotbar = 6,

    /// <summary>The chat history.</summary>
    ChatLog = 7,

    /// <summary>The name of the current target, empty when there is none.</summary>
    TargetName = 8,
}

/// <summary>
/// When an element is visible, expressed as a typed condition over the view state.
/// </summary>
/// <remarks>
/// Visibility is a document-level binding rather than a view-model boolean so a HUD can hide a group of
/// elements, such as the death screen, without every screen re-deriving the condition.
/// </remarks>
public enum HudVisibility : byte
{
    /// <summary>Always visible.</summary>
    Always = 0,

    /// <summary>Visible while the local player is alive.</summary>
    WhileAlive = 1,

    /// <summary>Visible while the local player is dead.</summary>
    WhileDead = 2,

    /// <summary>Visible while a target is selected.</summary>
    WhileHasTarget = 3,

    /// <summary>Visible while the chat has unread lines.</summary>
    WhileChatUnread = 4,
}

/// <summary>
/// One typed HUD element in a document.
/// </summary>
/// <remarks>
/// <para>
/// The element is immutable authored data. It carries identity, geometry, z-order, visibility, the typed
/// value it binds to, and the content references the view adapter resolves (a font asset and a UI atlas
/// image). It never carries a toolkit control, a brush, a delegate, or a mutable collection.
/// </para>
/// <para>
/// <see cref="TextKey"/> is a localization key, not translated text: the document never depends on the
/// active locale. <see cref="Binding"/> decides which typed value wins; a <see cref="HudBindingKind.None"/>
/// text element renders <see cref="TextKey"/>.
/// </para>
/// </remarks>
public sealed record HudElement
{
    /// <summary>The stable identity of the element; must be unique inside its document.</summary>
    public HudElementId Id { get; init; }

    /// <summary>The containing element, or <see cref="HudElementId.Empty"/> for a root element.</summary>
    public HudElementId Parent { get; init; }

    /// <summary>What the element draws.</summary>
    public HudElementKind Kind { get; init; }

    /// <summary>The anchor inside the parent.</summary>
    public HudAnchor Anchor { get; init; } = HudAnchor.TopLeft;

    /// <summary>The offset from the anchor, in design units.</summary>
    public HudOffset Offset { get; init; }

    /// <summary>The element size in design units.</summary>
    public HudSize Size { get; init; }

    /// <summary>The paint order; a larger value paints later and is nearer the viewer.</summary>
    public int ZOrder { get; init; }

    /// <summary>The typed condition that decides whether the element is visible.</summary>
    public HudVisibility Visibility { get; init; } = HudVisibility.Always;

    /// <summary>The typed runtime value the element displays.</summary>
    public HudBindingKind Binding { get; init; }

    /// <summary>The localization key for static text, or <see cref="CryBits.Content.Localization.LocalizationKey.Empty"/>.</summary>
    public CryBits.Content.Localization.LocalizationKey TextKey { get; init; }

    /// <summary>The theme text style token; required for text and bar value text.</summary>
    public string TextStyleToken { get; init; } = string.Empty;

    /// <summary>The content font asset, or <see cref="CryBits.Core.Ids.AssetId.Empty"/> to inherit the style font.</summary>
    public CryBits.Core.Ids.AssetId Font { get; init; }

    /// <summary>The content UI atlas image, or <see cref="CryBits.Core.Ids.AssetId.Empty"/> for a themed fill.</summary>
    public CryBits.Core.Ids.AssetId Image { get; init; }

    /// <summary>The zero-based hotbar slot for a <see cref="HudBindingKind.Hotbar"/> element, or <c>-1</c> for all.</summary>
    public int HotbarSlot { get; init; } = -1;

    /// <summary>Whether a button participates in the modal keyboard focus order.</summary>
    public bool IsFocusable { get; init; }
}
