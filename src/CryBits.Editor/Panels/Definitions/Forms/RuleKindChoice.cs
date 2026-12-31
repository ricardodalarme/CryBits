namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One condition or effect kind a rule row can hold.</summary>
/// <param name="Name">The name content files write.</param>
/// <param name="Type">The record type, or <see langword="null"/> for a kind the editor does not know.</param>
internal sealed record RuleKindChoice(string Name, Type? Type)
{
    /// <summary>The choice shown for a kind the editor does not know; its value is kept as written.</summary>
    public static readonly RuleKindChoice Unknown = new("Unknown (kept as written)", null);

    /// <summary>The words a game maker reads: "give_item" is "Give item".</summary>
    public string Label => Type is null ? Name : char.ToUpperInvariant(Name[0]) + Name[1..].Replace('_', ' ');

    /// <inheritdoc />
    public override string ToString() => Label;
}
