using System.Globalization;

namespace CryBits.Content.Definitions;

/// <summary>Colours of names, written as <c>#RRGGBB</c>.</summary>
public static class NameColors
{
    /// <summary>Reads <c>#RRGGBB</c>; the <c>#</c> may be left out.</summary>
    /// <param name="text">The text.</param>
    /// <param name="color">The colour.</param>
    public static bool TryParse(string? text, out LookTint color)
    {
        color = LookTint.White;
        var digits = text?.Trim().TrimStart('#');
        if (
            digits is not { Length: 6 }
            || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
        )
        {
            return false;
        }

        color = new LookTint((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <summary>Writes a colour as <c>#RRGGBB</c>.</summary>
    /// <param name="color">The colour.</param>
    public static string Format(LookTint color) =>
        FormattableString.Invariant($"#{color.R:X2}{color.G:X2}{color.B:X2}");
}
