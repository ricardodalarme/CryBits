namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>A calculated result: what it is and its value, or a sentence on its own.</summary>
internal sealed record Fact(string Label, string? Value = null)
{
    public override string ToString() => Value is null ? Label : $"{Label}: {Value}";
}
