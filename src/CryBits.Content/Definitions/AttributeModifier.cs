namespace CryBits.Content.Definitions;

/// <summary>
/// A flat change to one primary attribute.
/// </summary>
/// <param name="Kind">The attribute to change.</param>
/// <param name="Amount">The signed change applied to the attribute.</param>
public readonly record struct AttributeModifier(AttributeKind Kind, int Amount);
