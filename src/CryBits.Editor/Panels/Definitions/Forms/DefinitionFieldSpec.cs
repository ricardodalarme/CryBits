using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// One editable field of a definition, described independently of the view that renders it.
/// </summary>
public sealed record DefinitionFieldSpec
{
    /// <summary>The stable name used by the property grid and for field lookup.</summary>
    public required string Name { get; init; }

    /// <summary>The row label a game maker reads.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The category that groups the row.</summary>
    public string Category { get; init; } = "General";

    /// <summary>The tooltip that explains the row.</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>The target CLR value type of the field.</summary>
    public required Type ValueType { get; init; }

    /// <summary>The editor kind.</summary>
    public required DefinitionFieldKind Kind { get; init; }

    /// <summary>Reads the raw field value from a definition.</summary>
    public required Func<object, object?> Getter { get; init; }

    /// <summary>Replaces the field on a definition and returns the replacement.</summary>
    public required Func<object, object?, object> Setter { get; init; }

    /// <summary>What a number counts.</summary>
    public FormUnit Unit { get; init; }

    /// <summary>Validation and editor metadata attributes.</summary>
    public IReadOnlyList<Attribute> Attributes { get; init; } = [];

    /// <summary>Set for a colour: whether the game draws its transparency.</summary>
    public bool? ColorAlpha { get; init; }

    /// <summary>The catalog a reference field points at.</summary>
    public DefinitionReferenceKind ReferenceKind { get; init; }

    /// <summary>The CLR definition type of a reference field.</summary>
    public Type? ReferenceType { get; init; }

    /// <summary>The one kind of file an asset field offers, or <see langword="null"/> for any.</summary>
    public Content.Assets.AssetKind? AssetKind { get; init; }

    /// <summary>The files an asset takes when <see cref="AssetKind"/> names no single kind.</summary>
    public AssetFamily Assets { get; init; }

    /// <summary>Whether a reference field may be cleared.</summary>
    public bool OptionalReference { get; init; } = true;

    /// <summary>Whether the field must carry a value before the form is valid.</summary>
    public bool IsRequired { get; init; }

    /// <summary>The localization key prefix this text field writes under.</summary>
    public string? LocalizationPrefix { get; init; }

    /// <summary>The localization key suffix this text field writes under.</summary>
    public string? LocalizationSuffix { get; init; }

    /// <summary>The columns of a list field, or empty when the field is not a list.</summary>
    public IReadOnlyList<DefinitionListColumn> ListColumns { get; init; } = [];

    /// <summary>The row CLR type of a list field.</summary>
    public Type? ListRowType { get; init; }
}
