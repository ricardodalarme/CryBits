namespace CryBits.Editor.Panels.Rules.Catalog;

/// <summary>The yes or no answers and their limits, shared by the groups.</summary>
internal static class RuleInputs
{
    public static bool Flag(int value) =>
        value switch
        {
            0 => false,
            1 => true,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Type 1 for yes or 0 for no."),
        };

    public static int Within(int value, int most) =>
        value >= 0 && value <= most
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(value),
                FormattableString.Invariant($"Type a number from 0 to {most}.")
            );
}
