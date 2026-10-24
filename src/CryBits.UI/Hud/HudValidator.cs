using CryBits.Content.Assets;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.UI.Theme;
using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// Validates a typed HUD document before it is resolved, laid out, or published.
/// </summary>
/// <remarks>
/// <para>
/// Validation never mutates the document and never performs I/O. It reports every problem it finds,
/// ordered deterministically by <see cref="HudValidationReport"/>, so a content tool can show all the
/// errors in one pass.
/// </para>
/// <para>
/// <see cref="ValidateStructure(HudDocument)"/> checks only the document's own invariants (ids, parent
/// graph, geometry, typed bindings, style token names being present is a theme concern and needs a
/// context). <see cref="Validate(HudDocument, HudValidationContext)"/> adds the content-reference checks
/// against an asset catalog and an active theme. The runtime calls the structural pass at construction and
/// the binder calls the full pass, because a missing font is only knowable once a revision is loaded.
/// </para>
/// </remarks>
public static class HudValidator
{
    /// <summary>The largest accepted element id length.</summary>
    public const int MaxElementIdLength = 64;

    /// <summary>Validates a document's own invariants without content or theme lookups.</summary>
    /// <param name="document">The document to validate.</param>
    /// <returns>The canonical report.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    public static HudValidationReport ValidateStructure(HudDocument document) =>
        ValidateCore(document, context: null);

    /// <summary>Validates a document, its theme tokens, and its content references.</summary>
    /// <param name="document">The document to validate.</param>
    /// <param name="context">The asset catalog and theme to resolve references against.</param>
    /// <returns>The canonical report.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="document"/> or <paramref name="context"/> is <see langword="null"/>.
    /// </exception>
    public static HudValidationReport Validate(HudDocument document, HudValidationContext context)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);

        return ValidateCore(document, context);
    }

    private static HudValidationReport ValidateCore(HudDocument document, HudValidationContext? context)
    {
        ArgumentNullException.ThrowIfNull(document);

        var diagnostics = new List<Diagnostic>();
        var elements = document.SafeElements;

        if (string.IsNullOrWhiteSpace(document.Id))
        {
            diagnostics.Add(Error(HudValidationCodes.MissingDocumentId, "The HUD document has no id.", "<document>"));
        }
        else if (!IsValidName(document.Id))
        {
            diagnostics.Add(Error(
                HudValidationCodes.MissingDocumentId,
                FormattableString.Invariant($"The document id '{document.Id}' is not a lowercase dotted name."),
                document.Id));
        }

        if (document.DesignWidth <= 0 || document.DesignHeight <= 0)
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidDesignSize,
                FormattableString.Invariant(
                    $"The design surface {document.DesignWidth}x{document.DesignHeight} must be positive."),
                document.Id));
        }

        if (elements.IsDefaultOrEmpty)
        {
            diagnostics.Add(Error(HudValidationCodes.EmptyDocument, "The HUD document has no elements.", document.Id));

            return HudValidationReport.Create(diagnostics);
        }

        UiTheme? theme = context?.Theme;
        if (theme is not null && !document.Theme.IsEmpty && !document.Theme.Equals(theme.Id))
        {
            diagnostics.Add(new Diagnostic(
                HudValidationCodes.ThemeMismatch,
                DiagnosticSeverity.Warning,
                FormattableString.Invariant(
                    $"The document expects the theme '{document.Theme}' but was validated against '{theme.Id}'."),
                document.Id));
        }

        var byId = new Dictionary<HudElementId, HudElement>();
        foreach (var element in elements)
        {
            if (element is null)
            {
                diagnostics.Add(Error(
                    HudValidationCodes.InvalidElementId,
                    "The document contains a null element.",
                    document.Id));
                continue;
            }

            ValidateId(element, document, diagnostics);

            if (element.Id.IsEmpty)
            {
                continue;
            }

            if (!byId.TryAdd(element.Id, element))
            {
                diagnostics.Add(Error(
                    HudValidationCodes.DuplicateElementId,
                    FormattableString.Invariant($"The element id '{element.Id}' is used more than once."),
                    element.Id.Value));
            }
        }

        var reportedCycles = new HashSet<HudElementId>();
        var referencedStyles = new HashSet<string>(StringComparer.Ordinal);

        foreach (var element in elements)
        {
            if (element is null || element.Id.IsEmpty)
            {
                continue;
            }

            ValidateGeometry(element, diagnostics);
            ValidateParent(element, byId, diagnostics, reportedCycles);
            ValidateBinding(element, diagnostics, referencedStyles);
        }

        if (context is not null)
        {
            ValidateStyles(referencedStyles, document, context, diagnostics);
            ValidateContentReferences(elements, context, diagnostics);
        }

        return HudValidationReport.Create(diagnostics);
    }

    private static void ValidateId(
        HudElement element,
        HudDocument document,
        List<Diagnostic> diagnostics)
    {
        if (element.Id.IsEmpty)
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidElementId,
                "An element has no id.",
                document.Id));
            return;
        }

        if (element.Id.Value.Length > MaxElementIdLength || !IsValidName(element.Id.Value))
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidElementId,
                FormattableString.Invariant(
                    $"The element id '{element.Id}' is not a lowercase dotted name of at most {MaxElementIdLength} characters."),
                element.Id.Value));
        }
    }

    private static void ValidateGeometry(HudElement element, List<Diagnostic> diagnostics)
    {
        if (!Enum.IsDefined(element.Kind))
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidKind,
                FormattableString.Invariant($"The element '{element.Id}' has an undefined kind."),
                element.Id.Value));
        }

        if (!HudAnchors.IsDefined(element.Anchor))
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidAnchor,
                FormattableString.Invariant(
                    $"The element '{element.Id}' has an anchor outside 0..{HudAnchors.MaxValue}."),
                element.Id.Value));
        }

        if (!element.Size.StretchWidth && element.Size.Width <= 0)
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidSize,
                FormattableString.Invariant(
                    $"The element '{element.Id}' has a non-positive fixed width ({element.Size.Width})."),
                element.Id.Value));
        }

        if (!element.Size.StretchHeight && element.Size.Height <= 0)
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidSize,
                FormattableString.Invariant(
                    $"The element '{element.Id}' has a non-positive fixed height ({element.Size.Height})."),
                element.Id.Value));
        }

        if (!element.Size.StretchWidth && element.Offset.Right != 0)
        {
            diagnostics.Add(new Diagnostic(
                HudValidationCodes.UnusedInset,
                DiagnosticSeverity.Warning,
                FormattableString.Invariant(
                    $"The element '{element.Id}' sets a right inset on a fixed width; it will be ignored."),
                element.Id.Value));
        }

        if (!element.Size.StretchHeight && element.Offset.Bottom != 0)
        {
            diagnostics.Add(new Diagnostic(
                HudValidationCodes.UnusedInset,
                DiagnosticSeverity.Warning,
                FormattableString.Invariant(
                    $"The element '{element.Id}' sets a bottom inset on a fixed height; it will be ignored."),
                element.Id.Value));
        }
    }

    private static void ValidateParent(
        HudElement element,
        Dictionary<HudElementId, HudElement> byId,
        List<Diagnostic> diagnostics,
        HashSet<HudElementId> reportedCycles)
    {
        if (element.Parent.IsEmpty)
        {
            return;
        }

        if (element.Parent.Equals(element.Id))
        {
            diagnostics.Add(Error(
                HudValidationCodes.SelfParent,
                FormattableString.Invariant($"The element '{element.Id}' is its own parent."),
                element.Id.Value));
            return;
        }

        if (!byId.TryGetValue(element.Parent, out HudElement? parent))
        {
            diagnostics.Add(Error(
                HudValidationCodes.UnknownParent,
                FormattableString.Invariant(
                    $"The element '{element.Id}' names the unknown parent '{element.Parent}'."),
                element.Id.Value));
            return;
        }

        if (parent.Kind != HudElementKind.Container)
        {
            diagnostics.Add(Error(
                HudValidationCodes.ParentNotContainer,
                FormattableString.Invariant(
                    $"The element '{element.Id}' is parented to '{parent.Id}', which is not a container."),
                element.Id.Value));
        }

        if (reportedCycles.Contains(element.Id))
        {
            return;
        }

        var visited = new HashSet<HudElementId> { element.Id };
        HudElementId current = element.Parent;
        while (!current.IsEmpty)
        {
            if (!visited.Add(current))
            {
                diagnostics.Add(Error(
                    HudValidationCodes.ParentCycle,
                    FormattableString.Invariant(
                        $"The parent chain of '{element.Id}' loops through '{current}'."),
                    element.Id.Value));

                foreach (HudElementId cycleId in visited)
                {
                    reportedCycles.Add(cycleId);
                }

                return;
            }

            if (!byId.TryGetValue(current, out HudElement? next))
            {
                return;
            }

            current = next.Parent;
        }
    }

    private static void ValidateBinding(
        HudElement element,
        List<Diagnostic> diagnostics,
        HashSet<string> referencedStyles)
    {
        bool requiresStyle = element.Kind is HudElementKind.Text or HudElementKind.Bar or HudElementKind.Button;
        bool hasStyle = !string.IsNullOrWhiteSpace(element.TextStyleToken);

        if (requiresStyle && !hasStyle)
        {
            diagnostics.Add(Error(
                HudValidationCodes.UnknownStyleToken,
                FormattableString.Invariant($"The element '{element.Id}' has no text style token."),
                element.Id.Value));
        }

        if (hasStyle)
        {
            referencedStyles.Add(element.TextStyleToken);
        }

        if (!Enum.IsDefined(element.Binding) || !Enum.IsDefined(element.Visibility))
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidBinding,
                FormattableString.Invariant($"The element '{element.Id}' has an undefined binding or visibility."),
                element.Id.Value));
            return;
        }

        bool textBinding = element.Binding is not HudBindingKind.None;

        switch (element.Kind)
        {
            case HudElementKind.Text:
                if (!textBinding && element.TextKey.IsEmpty)
                {
                    diagnostics.Add(Error(
                        HudValidationCodes.MissingTextKey,
                        FormattableString.Invariant(
                            $"The text element '{element.Id}' has neither a binding nor a text key."),
                        element.Id.Value));
                }

                if (textBinding && !element.TextKey.IsEmpty)
                {
                    diagnostics.Add(new Diagnostic(
                        HudValidationCodes.UnusedTextKey,
                        DiagnosticSeverity.Warning,
                        FormattableString.Invariant(
                            $"The text element '{element.Id}' binds a runtime value and ignores its text key."),
                        element.Id.Value));
                }

                break;

            case HudElementKind.Button:
                if (!textBinding && element.TextKey.IsEmpty)
                {
                    diagnostics.Add(Error(
                        HudValidationCodes.MissingTextKey,
                        FormattableString.Invariant($"The button '{element.Id}' has no label."),
                        element.Id.Value));
                }

                if (element.Binding != HudBindingKind.None)
                {
                    diagnostics.Add(Error(
                        HudValidationCodes.InvalidBinding,
                        FormattableString.Invariant($"The button '{element.Id}' cannot bind a runtime value."),
                        element.Id.Value));
                }

                break;

            case HudElementKind.Bar:
                if (element.Binding is not (HudBindingKind.Health or HudBindingKind.Mana or HudBindingKind.Experience))
                {
                    diagnostics.Add(Error(
                        HudValidationCodes.InvalidBinding,
                        FormattableString.Invariant(
                            $"The bar '{element.Id}' must bind health, mana, or experience."),
                        element.Id.Value));
                }

                break;

            case HudElementKind.Image:
                if (element.Binding != HudBindingKind.None)
                {
                    diagnostics.Add(Error(
                        HudValidationCodes.InvalidBinding,
                        FormattableString.Invariant(
                            $"The image element '{element.Id}' cannot bind a runtime value."),
                        element.Id.Value));
                }

                break;

            case HudElementKind.Container:
                if (element.Binding != HudBindingKind.None)
                {
                    diagnostics.Add(Error(
                        HudValidationCodes.InvalidBinding,
                        FormattableString.Invariant(
                            $"The container element '{element.Id}' cannot bind a runtime value."),
                        element.Id.Value));
                }

                if (!element.Image.IsEmpty)
                {
                    // A container is layout only; an image on it would be authored but never drawn. Reject it
                    // instead of accepting a document that renders differently from its intent.
                    diagnostics.Add(Error(
                        HudValidationCodes.ContainerImage,
                        FormattableString.Invariant(
                            $"The container element '{element.Id}' carries an image; use an image element."),
                        element.Id.Value));
                }

                break;

            default:
                break;
        }

        if (element.Kind == HudElementKind.Image && element.Image.IsEmpty)
        {
            diagnostics.Add(Error(
                HudValidationCodes.MissingImage,
                FormattableString.Invariant($"The image element '{element.Id}' has no image asset."),
                element.Id.Value));
        }

        if (element.Binding == HudBindingKind.Hotbar)
        {
            if (element.HotbarSlot < -1 || element.HotbarSlot >= HudLimits.HotbarSlotCount)
            {
                diagnostics.Add(Error(
                    HudValidationCodes.InvalidHotbarSlot,
                    FormattableString.Invariant(
                        $"The hotbar element '{element.Id}' has the slot index {element.HotbarSlot}; expected -1..{HudLimits.HotbarSlotCount - 1}."),
                    element.Id.Value));
            }
        }
        else if (element.HotbarSlot != -1)
        {
            diagnostics.Add(Error(
                HudValidationCodes.InvalidHotbarSlot,
                FormattableString.Invariant(
                    $"The element '{element.Id}' sets a hotbar slot but does not bind the hotbar."),
                element.Id.Value));
        }
    }

    private static void ValidateStyles(
        HashSet<string> referencedStyles,
        HudDocument document,
        HudValidationContext context,
        List<Diagnostic> diagnostics)
    {
        foreach (string token in referencedStyles.Order(StringComparer.Ordinal))
        {
            if (!context.Theme.TryGetTextStyle(token, out UiTextStyle? style))
            {
                diagnostics.Add(Error(
                    HudValidationCodes.UnknownStyleToken,
                    FormattableString.Invariant(
                        $"The theme '{context.Theme.Id}' does not define the text style '{token}'."),
                    document.Id));
                continue;
            }

            if (!style.Font.IsEmpty)
            {
                ValidateAsset(
                    style.Font,
                    AssetKind.Font,
                    HudValidationCodes.MissingFont,
                    FormattableString.Invariant($"The style '{token}' font"),
                    context.Assets,
                    diagnostics);
            }
        }
    }

    private static void ValidateContentReferences(
        ImmutableArray<HudElement> elements,
        HudValidationContext context,
        List<Diagnostic> diagnostics)
    {
        foreach (var element in elements)
        {
            if (element is null || element.Id.IsEmpty)
            {
                continue;
            }

            if (!element.Font.IsEmpty)
            {
                ValidateAsset(
                    element.Font,
                    AssetKind.Font,
                    HudValidationCodes.MissingFont,
                    FormattableString.Invariant($"The element '{element.Id}' font"),
                    context.Assets,
                    diagnostics);
            }

            if (!element.Image.IsEmpty)
            {
                ValidateAsset(
                    element.Image,
                    [AssetKind.UiAtlas, AssetKind.Texture, AssetKind.SpriteSheet],
                    HudValidationCodes.MissingImage,
                    FormattableString.Invariant($"The element '{element.Id}' image"),
                    context.Assets,
                    diagnostics);
            }
        }
    }

    private static bool ValidateAsset(
        AssetId id,
        AssetKind expected,
        string missingCode,
        string description,
        AssetCatalog assets,
        List<Diagnostic> diagnostics)
    {
        if (!assets.TryGet(id, out AssetDescriptor? descriptor))
        {
            diagnostics.Add(Error(
                missingCode,
                FormattableString.Invariant($"{description} asset '{id.Value:D}' is not in the catalog."),
                id.Value.ToString("D")));
            return false;
        }

        if (descriptor.Kind != expected)
        {
            diagnostics.Add(Error(
                HudValidationCodes.AssetKindMismatch,
                FormattableString.Invariant(
                    $"{description} asset is {descriptor.Kind}, expected {expected}."),
                id.Value.ToString("D")));
            return false;
        }

        return true;
    }

    private static bool ValidateAsset(
        AssetId id,
        ReadOnlySpan<AssetKind> expected,
        string missingCode,
        string description,
        AssetCatalog assets,
        List<Diagnostic> diagnostics)
    {
        if (!assets.TryGet(id, out AssetDescriptor? descriptor))
        {
            diagnostics.Add(Error(
                missingCode,
                FormattableString.Invariant($"{description} asset '{id.Value:D}' is not in the catalog."),
                id.Value.ToString("D")));
            return false;
        }

        foreach (AssetKind kind in expected)
        {
            if (descriptor.Kind == kind)
            {
                return true;
            }
        }

        diagnostics.Add(Error(
            HudValidationCodes.AssetKindMismatch,
            FormattableString.Invariant($"{description} asset is {descriptor.Kind}, expected a drawable UI asset."),
            id.Value.ToString("D")));
        return false;
    }

    private static bool IsValidName(string value)
    {
        if (value.Length == 0 || !char.IsAsciiLetterLower(value[0]))
        {
            return false;
        }

        foreach (char character in value)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character)
                && character is not ('.' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static Diagnostic Error(string code, string message, string source) =>
        new(code, DiagnosticSeverity.Error, message, source);
}

/// <summary>
/// HUD-wide limits shared by validation and the layout.
/// </summary>
public static class HudLimits
{
    /// <summary>The number of hotbar slots a document may address.</summary>
    public const int HotbarSlotCount = 10;

    /// <summary>The number of chat lines the binder renders into one chat element.</summary>
    public const int VisibleChatLines = 8;
}
