using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One editable condition or effect row, backed by the value it came from.</summary>
internal abstract record RuleRow
{
    /// <summary>The kind the row holds.</summary>
    public RuleKindChoice Kind { get; init; } = RuleKindChoice.Unknown;

    /// <summary>The field values shown for the row.</summary>
    public ImmutableDictionary<string, object?> Values
    {
        get;
        init => field = value ?? [];
    } = [];

    /// <summary>
    /// The authored value, so a kind the editor does not know or a field it does not show survives an edit.
    /// </summary>
    public object? Original { get; init; }

    internal object? Get(string path) => Values.TryGetValue(path, out var value) ? value : null;

    internal abstract RuleRow WithValue(string path, object? value);

    internal abstract RuleRow WithKind(RuleKindChoice kind);
}
