using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One column of an editable list field.</summary>
public sealed record DefinitionListColumn
{
    /// <summary>The member name on the row value.</summary>
    public required string Name { get; init; }

    /// <summary>The column header a game maker reads.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The target type of the column value.</summary>
    public Type ValueType { get; init; } = typeof(string);

    /// <summary>The editor kind.</summary>
    public DefinitionFieldKind Kind { get; init; } = DefinitionFieldKind.Text;

    /// <summary>The catalog a reference column points at.</summary>
    public DefinitionReferenceKind ReferenceKind { get; init; }

    /// <summary>The CLR definition type of a reference column.</summary>
    public Type? ReferenceType { get; init; }

    /// <summary>The one kind of file an asset column offers, or <see langword="null"/> for any.</summary>
    public Content.Assets.AssetKind? AssetKind { get; init; }

    /// <summary>The files an asset takes when <see cref="AssetKind"/> names no single kind.</summary>
    public AssetFamily Assets { get; init; }

    /// <summary>Set for a colour: whether the game draws its transparency.</summary>
    public bool? ColorAlpha { get; init; }

    /// <summary>Whether the value may be empty.</summary>
    public bool Optional { get; init; } = true;

    /// <summary>The lowest accepted number, or <see langword="null"/>.</summary>
    public int? Minimum { get; init; }

    /// <summary>The highest accepted number, or <see langword="null"/>.</summary>
    public int? Maximum { get; init; }

    /// <summary>What a number counts.</summary>
    public FormUnit Unit { get; init; }

    /// <summary>The value a new row starts with.</summary>
    public object? DefaultValue { get; init; }

    /// <summary>The choices of a list column that is not an enum, or <see langword="null"/>.</summary>
    public IReadOnlyList<object>? Options { get; init; }

    /// <summary>Whether the column shows for a row, judged by the value of the row's first column.</summary>
    public Func<object?, bool>? VisibleFor { get; init; }

    /// <summary>The nested row type of a nested list column.</summary>
    public Type? ListRowType { get; init; }

    /// <summary>The columns of a nested list column, or empty when the column is not a nested list.</summary>
    public IReadOnlyList<DefinitionListColumn> NestedColumns { get; init; } = [];

    /// <summary>Whether the nested list holds rows of the same kind as this one, shown under its row.</summary>
    public bool IsGroup { get; init; }

    /// <summary>Reads the column value from a row.</summary>
    public Func<object, object?>? Getter { get; init; }

    /// <summary>Writes the column value onto a row and returns the replacement row.</summary>
    public Func<object, object?, object>? Setter { get; init; }

    internal object? Read(object row) => Getter is not null ? Getter(row) : RecordAccess.GetMember(row, Name);

    internal object Write(object row, object? value) =>
        Setter is not null ? Setter(row, value) : RecordAccess.SetMember(row, Name, value);
}
