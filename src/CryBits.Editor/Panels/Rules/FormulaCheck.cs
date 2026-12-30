using CryBits.Content.Formulas;

namespace CryBits.Editor.Panels.Rules;

/// <summary>A typed damage formula: parsed, or what is wrong with it. Empty text is valid and has no formula.</summary>
internal readonly record struct FormulaCheck(Formula? Formula, string Error, bool UnknownName)
{
    public bool IsValid => Error.Length == 0;

    public static FormulaCheck Of(string input)
    {
        var text = input.Trim();
        if (text.Length == 0)
        {
            return new(null, string.Empty, false);
        }

        if (!Formula.TryParse(text, out var formula, out var error))
        {
            var position = error!.Value.Position;
            var word = WordAt(text, position);
            var where = word.Length == 0 ? string.Empty : $" ('{word}')";
            return new(null, $"Character {position + 1}{where}: {error.Value.Message}", false);
        }

        if (FormulaNames.UnknownInDamage(formula).FirstOrDefault() is { } unknown)
        {
            var position = text.IndexOf(unknown, StringComparison.Ordinal);
            var message =
                position >= 0
                    ? $"Character {position + 1} ('{unknown}'): unknown name. Check the spelling."
                    : $"Unknown name '{unknown}'. Check the spelling.";
            return new(formula, message, true);
        }

        return new(formula, string.Empty, false);
    }

    public static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c is '_' or '.';

    private static string WordAt(string text, int position)
    {
        if (position < 0 || position >= text.Length)
        {
            return string.Empty;
        }

        var start = position;
        while (start > 0 && IsNameCharacter(text[start - 1]))
        {
            start--;
        }

        var end = position;
        while (end < text.Length && IsNameCharacter(text[end]))
        {
            end++;
        }

        return text[start..end];
    }
}
