namespace CryBits.Content.Formulas;

/// <summary>Which names a formula can read, so a misspelled one is reported instead of counting as zero.</summary>
public static class FormulaNames
{
    private static readonly HashSet<string> BuiltIn = Build();

    /// <summary>The names in <paramref name="formula"/> that nothing answers.</summary>
    /// <param name="formula">The parsed formula.</param>
    /// <param name="extra">Names only this place answers, such as <c>base</c> in the damage formula.</param>
    public static IEnumerable<string> Unknown(Formula formula, params string[] extra)
    {
        ArgumentNullException.ThrowIfNull(formula);
        return formula.Identifiers.Where(name =>
            !BuiltIn.Contains(name)
            && !IsVariable(name)
            && !extra.Contains(name, StringComparer.Ordinal));
    }

    /// <summary>
    /// The names in the damage formula that nothing answers. A hit is computed from the two fighters alone,
    /// so it reads no variables and no party, only <c>base</c> and what each fighter is.
    /// </summary>
    /// <param name="formula">The parsed damage formula.</param>
    public static IEnumerable<string> UnknownInDamage(Formula formula)
    {
        ArgumentNullException.ThrowIfNull(formula);
        return formula.Identifiers.Where(name => name != "base" && (name == "party.size" || !BuiltIn.Contains(name)));
    }

    private static bool IsVariable(string name) =>
        name.StartsWith("var.", StringComparison.Ordinal) || name.StartsWith("world.", StringComparison.Ordinal);

    private static HashSet<string> Build()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var completion in FormulaCompletions.BuiltIn)
        {
            if (completion.Kind != FormulaCompletionKind.Variable)
            {
                continue;
            }

            names.Add(completion.Name);
            if (!completion.Name.Contains('.', StringComparison.Ordinal))
            {
                names.Add("target." + completion.Name);
            }
        }

        return names;
    }
}
