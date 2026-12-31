using System.Collections.Immutable;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One field a condition or effect record can have, read and written through a rule row.</summary>
/// <param name="Path">The dotted property path on the record.</param>
/// <param name="ValueType">The declared property type.</param>
/// <param name="Label">The words a game maker reads.</param>
/// <param name="Help">What the value does.</param>
/// <param name="Form">The record's own form metadata, when it has any.</param>
/// <param name="Owners">The record types that have this field.</param>
internal sealed record RuleField(
    string Path,
    Type ValueType,
    string Label,
    string Help,
    FormAttribute? Form,
    ImmutableHashSet<Type> Owners
)
{
    /// <summary>Whether the field holds the nested conditions of the record.</summary>
    internal bool IsConditions => ValueType == typeof(ImmutableArray<Condition>);
}
