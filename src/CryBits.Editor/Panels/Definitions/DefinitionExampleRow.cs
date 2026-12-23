namespace CryBits.Editor.Panels.Definitions;

/// <summary>One row of the live example character shown on the stats page.</summary>
/// <param name="Name">The display name of the stat.</param>
/// <param name="Value">The computed example value, or <c>?</c> when the formula cannot be resolved yet.</param>
public sealed record DefinitionExampleRow(string Name, string Value)
{
    /// <inheritdoc />
    public override string ToString() => $"{Name}: {Value}";
}
