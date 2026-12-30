using CryBits.Content.Definitions;
using CryBits.Content.Formulas;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The names offered for the word being typed in the damage formula.</summary>
internal static class FormulaCompletionProvider
{
    private const int Most = 10;

    private static readonly FormulaCompletion Base = new(
        "base",
        FormulaCompletionKind.Variable,
        "Base damage from the combat rules."
    );

    public static IReadOnlyList<FormulaCompletion> For(string input, IReadOnlyList<VariableDefinition> variables)
    {
        var token = input[TokenStart(input)..];
        List<FormulaCompletion> all = [Base, .. FormulaCompletions.BuiltIn];
        foreach (var variable in variables)
        {
            if (variable.Scope == VariableScope.Character)
            {
                all.Add(Named($"var.{variable.Key}", $"Character variable '{variable.Key}'."));
            }
            else if (variable.Scope == VariableScope.World)
            {
                all.Add(Named($"world.{variable.Key}", $"World variable '{variable.Key}'."));
            }
        }

        if (token.Length == 0)
        {
            return [.. all.Take(Most)];
        }

        return
        [
            .. all.Where(c => c.Name.Contains(token, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.Name.StartsWith(token, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Take(Most),
        ];
    }

    /// <summary>The formula with the word being typed replaced by a completion.</summary>
    public static string Insert(string input, string name) => input[..TokenStart(input)] + name;

    private static int TokenStart(string text)
    {
        var i = text.Length;
        while (i > 0 && FormulaCheck.IsNameCharacter(text[i - 1]))
        {
            i--;
        }

        return i;
    }

    private static FormulaCompletion Named(string name, string description) =>
        new(name, FormulaCompletionKind.Variable, description);
}
