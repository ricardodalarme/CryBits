namespace CryBits.Content.Definitions;

/// <summary>
/// A flat or percent change to one primary attribute.
/// </summary>
/// <param name="Kind">The attribute to change.</param>
/// <param name="Amount">The signed change; a percent change is in parts per thousand of the flat value.</param>
/// <param name="Percent">Whether <paramref name="Amount"/> is a percent change in per mille rather than a flat amount.</param>
/// <param name="PerLevel">Whether the change applies once per level above 1.</param>
public readonly record struct AttributeModifier(
    [property: Form("Attribute")]
    AttributeKind Kind,
    [property: Form("Amount")]
    int Amount,
    [property: Form("Percent")]
    bool Percent = false,
    [property: Form("Per level")]
    bool PerLevel = false);
