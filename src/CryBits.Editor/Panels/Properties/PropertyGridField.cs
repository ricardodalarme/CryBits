using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// Describes one editable value of an immutable record for the property grid.
/// </summary>
/// <remarks>
/// The getter reads the current immutable value. The setter receives that current value and the value
/// the grid produced, validates it, stages a workspace edit, and returns the replacement record. It
/// never changes the record it receives. A <see langword="null"/> setter makes the row read-only.
/// </remarks>
public sealed record PropertyGridField
{
    /// <summary>The stable property name, used for lookup and automation names.</summary>
    public required string Name { get; init; }

    /// <summary>The row label a game maker reads.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The category that groups the row.</summary>
    public string Category { get; init; } = "General";

    /// <summary>The tooltip that explains the row.</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>What a number counts.</summary>
    public FormUnit Unit { get; init; }

    /// <summary>The value type the grid edits.</summary>
    public required Type ValueType { get; init; }

    /// <summary>Reads the current value from the immutable record.</summary>
    public required Func<object, object?> Getter { get; init; }

    /// <summary>
    /// Validates a new value, stages its edit and returns the replacement record, or
    /// <see langword="null"/> when the row is read-only.
    /// </summary>
    public Func<object, object?, object?>? Setter { get; init; }

    /// <summary>
    /// Additional <see cref="System.ComponentModel.DataAnnotations.RangeAttribute"/> and other
    /// attributes that drive validation and the cell editor.
    /// </summary>
    public IReadOnlyList<Attribute> Attributes { get; init; } = [];

    /// <summary>The reference choices of a reference row, or <see langword="null"/> for other rows.</summary>
    public IReadOnlyList<ReferenceChoice>? Choices { get; init; }

    /// <summary>Whether the reference picker offers a clear button.</summary>
    public bool CanClear { get; init; } = true;

    /// <summary>Set for a colour: whether the game draws its transparency.</summary>
    public bool? ColorAlpha { get; init; }

    /// <summary>Whether the choices are pictures or sounds.</summary>
    public bool IsAsset { get; init; }

    /// <summary>The columns of a list row, or <see langword="null"/> for scalar rows.</summary>
    public IReadOnlyList<PropertyGridListColumn>? ListColumns { get; init; }
}
