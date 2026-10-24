namespace CryBits.UI.Hud;

/// <summary>
/// The stable diagnostic codes reported by <see cref="HudValidator"/>.
/// </summary>
/// <remarks>
/// Every code has the <c>ui.hud.&lt;area&gt;.&lt;rule&gt;</c> shape and is part of the tooling contract:
/// only the human-readable message may be reworded. The codes are grouped by the thing they validate —
/// document identity, element identity, the parent graph, geometry, typed bindings, and content
/// references — so a tool can filter without parsing a message.
/// </remarks>
public static class HudValidationCodes
{
    /// <summary>The document has no stable identity.</summary>
    public const string MissingDocumentId = "ui.hud.document.missing-id";

    /// <summary>The design surface has a non-positive dimension.</summary>
    public const string InvalidDesignSize = "ui.hud.document.design-size";

    /// <summary>The document has no elements.</summary>
    public const string EmptyDocument = "ui.hud.document.empty";

    /// <summary>An element id is empty or is not a lowercase dotted name.</summary>
    public const string InvalidElementId = "ui.hud.identity.invalid-id";

    /// <summary>Two elements share an id.</summary>
    public const string DuplicateElementId = "ui.hud.identity.duplicate-id";

    /// <summary>An element names a parent that does not exist.</summary>
    public const string UnknownParent = "ui.hud.graph.unknown-parent";

    /// <summary>An element is its own parent.</summary>
    public const string SelfParent = "ui.hud.graph.self-parent";

    /// <summary>The parent chain loops.</summary>
    public const string ParentCycle = "ui.hud.graph.cycle";

    /// <summary>The parent is not a container.</summary>
    public const string ParentNotContainer = "ui.hud.graph.parent-not-container";

    /// <summary>An anchor value is outside the defined nine-point range.</summary>
    public const string InvalidAnchor = "ui.hud.geometry.anchor";

    /// <summary>A fixed axis has a non-positive size.</summary>
    public const string InvalidSize = "ui.hud.geometry.size";

    /// <summary>An opposite inset is set on a fixed axis and will be ignored.</summary>
    public const string UnusedInset = "ui.hud.geometry.unused-inset";

    /// <summary>An element kind value is not defined.</summary>
    public const string InvalidKind = "ui.hud.element.kind";

    /// <summary>A text or button element does not name a localization key.</summary>
    public const string MissingTextKey = "ui.hud.content.missing-text-key";

    /// <summary>A non-text element carries a text key that can never render.</summary>
    public const string UnusedTextKey = "ui.hud.content.unused-text-key";

    /// <summary>A binding is not valid for the element kind.</summary>
    public const string InvalidBinding = "ui.hud.binding.kind";

    /// <summary>A hotbar slot index is out of range or used by a non-hotbar binding.</summary>
    public const string InvalidHotbarSlot = "ui.hud.binding.hotbar-slot";

    /// <summary>A text style token is missing, or the theme does not define it.</summary>
    public const string UnknownStyleToken = "ui.hud.theme.unknown-style";

    /// <summary>The document names a theme other than the validation theme.</summary>
    public const string ThemeMismatch = "ui.hud.theme.mismatch";

    /// <summary>A font asset reference is absent from the asset catalog.</summary>
    public const string MissingFont = "ui.hud.asset.missing-font";

    /// <summary>An image asset reference is absent from the asset catalog.</summary>
    public const string MissingImage = "ui.hud.asset.missing-image";

    /// <summary>A font or image reference resolves to the wrong asset kind.</summary>
    public const string AssetKindMismatch = "ui.hud.asset.wrong-kind";

    /// <summary>A container carries an image, but containers never draw one.</summary>
    public const string ContainerImage = "ui.hud.element.container-image";
}
