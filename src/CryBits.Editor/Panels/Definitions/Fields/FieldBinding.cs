using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>What one field control needs to show a value and to change it.</summary>
/// <remarks>A top-level field writes into the record; a cell of a list writes into its row.</remarks>
internal sealed record FieldBinding
{
    /// <summary>The automation name.</summary>
    public required string Name { get; init; }

    public required string Label { get; init; }

    public string Help { get; init; } = string.Empty;

    public required Type ValueType { get; init; }

    public required Func<object?> Read { get; init; }

    /// <summary>Writes a new value, or throws <see cref="ArgumentException"/> with what is wrong with it.</summary>
    public required Action<object?> Write { get; init; }

    public Func<IReadOnlyList<ReferenceChoice>>? Choices { get; init; }

    public IReadOnlyList<object>? Options { get; init; }

    /// <summary>The columns of a list, read each time because their choices follow the project.</summary>
    public Func<IReadOnlyList<PropertyGridListColumn>>? Columns { get; init; }

    public decimal? Minimum { get; init; }

    public decimal? Maximum { get; init; }

    /// <summary>What a number counts.</summary>
    public FormUnit Unit { get; init; }

    public bool CanClear { get; init; } = true;

    /// <summary>Set for a colour: whether the game draws its transparency.</summary>
    public bool? ColorAlpha { get; init; }

    /// <summary>Whether a reference picks a picture or sound rather than a definition.</summary>
    public bool IsAsset { get; init; }
}
