using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Properties;

/// <summary>One column of an editable property-grid list.</summary>
public sealed record PropertyGridListColumn
{
    /// <summary>The stable column name.</summary>
    public required string Name { get; init; }

    /// <summary>The header a game maker reads.</summary>
    public required string DisplayName { get; init; }

    /// <summary>What a number counts.</summary>
    public FormUnit Unit { get; init; }

    /// <summary>The CLR type the editor produces.</summary>
    public required Type ValueType { get; init; }

    /// <summary>Set for a colour: whether the game draws its transparency.</summary>
    public bool? ColorAlpha { get; init; }

    /// <summary>The options of an enum column, or <see langword="null"/>.</summary>
    public IReadOnlyList<object>? Options { get; init; }

    /// <summary>The searchable choices of a reference or optional-choice column, or <see langword="null"/>.</summary>
    public IReadOnlyList<ReferenceChoice>? Choices { get; init; }

    /// <summary>Whether a reference choice may be cleared.</summary>
    public bool CanClear { get; init; } = true;

    /// <summary>Whether the choices are pictures or sounds.</summary>
    public bool IsAsset { get; init; }

    /// <summary>The lowest number a numeric cell accepts, or <see langword="null"/>.</summary>
    public double? Minimum { get; init; }

    /// <summary>The highest number a numeric cell accepts, or <see langword="null"/>.</summary>
    public double? Maximum { get; init; }

    /// <summary>The value a new row starts with, in editor form.</summary>
    public object? DefaultValue { get; init; }

    /// <summary>The minimum length a text cell accepts.</summary>
    public int? MinimumTextLength { get; init; }

    /// <summary>Whether the column shows for a row, judged by the value of the row's first column.</summary>
    public Func<object?, bool>? VisibleFor { get; init; }

    /// <summary>The columns of a nested list cell, or <see langword="null"/> when the cell is not a list.</summary>
    public IReadOnlyList<PropertyGridListColumn>? NestedColumns { get; init; }

    /// <summary>Whether the nested list holds rows of the same kind as this one, shown under its row.</summary>
    public bool IsGroup { get; init; }
}

/// <summary>One row of an editable property-grid list.</summary>
public sealed class PropertyGridListRow
{
    /// <summary>Creates a row with one editor value per column.</summary>
    public PropertyGridListRow(object?[] values)
    {
        Values = values;
    }

    /// <summary>The editor values, in column order.</summary>
    [SuppressMessage(
        "Performance",
        "CA1819:Properties should not return arrays",
        Justification = "The editor mutates the row's cells in place."
    )]
    public object?[] Values { get; }

    /// <summary>Compares two rows by their editor values.</summary>
    public bool ValuesEqual(PropertyGridListRow other)
    {
        if (Values.Length != other.Values.Length)
        {
            return false;
        }

        for (var i = 0; i < Values.Length; i++)
        {
            if (!Equals(Values[i], other.Values[i]))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>The value an editable property-grid list row shows.</summary>
public sealed class PropertyGridListValue : IEquatable<PropertyGridListValue>
{
    /// <summary>Creates a list value from its rows.</summary>
    public PropertyGridListValue(IReadOnlyList<PropertyGridListRow> rows)
    {
        Rows = rows;
    }

    /// <summary>The rows in display order.</summary>
    public IReadOnlyList<PropertyGridListRow> Rows { get; }

    /// <inheritdoc />
    public bool Equals(PropertyGridListValue? other)
    {
        if (other is null || Rows.Count != other.Rows.Count)
        {
            return false;
        }

        for (var i = 0; i < Rows.Count; i++)
        {
            if (!Rows[i].ValuesEqual(other.Rows[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as PropertyGridListValue);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var row in Rows)
        {
            foreach (var value in row.Values)
            {
                hash.Add(value);
            }
        }

        return hash.ToHashCode();
    }
}
