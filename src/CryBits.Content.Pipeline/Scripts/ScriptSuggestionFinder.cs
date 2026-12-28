using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// Finds a likely intended name for the common Roslyn "name or member not found" errors.
/// </summary>
/// <remarks>
/// Roslyn already reports the exact file, line, and column, but a beginner script error such as
/// <c>e.Levl</c> is easier to fix when the diagnostic names <c>Level</c>. The finder only inspects
/// the error path: it compares the missing name with the members of the receiver type or with the
/// symbols visible at the position, and returns the closest candidate when the edit distance is
/// small.
/// </remarks>
internal static class ScriptSuggestionFinder
{
    /// <summary>Returns a suggestion for a compiler diagnostic, or <see langword="null"/> when none is known.</summary>
    /// <param name="diagnostic">The Roslyn diagnostic.</param>
    /// <param name="model">The semantic model of the diagnostic's syntax tree.</param>
    /// <returns>The suggestion text, or <see langword="null"/>.</returns>
    internal static string? Suggest(Diagnostic diagnostic, SemanticModel? model)
    {
        if (model is null || !diagnostic.Location.IsInSource)
        {
            return null;
        }

        var position = diagnostic.Location.SourceSpan.Start;
        var token = model.SyntaxTree.GetRoot().FindToken(position);
        var node = token.Parent;
        if (node is null)
        {
            return null;
        }

        return diagnostic.Id switch
        {
            "CS1061" or "CS0117" => SuggestMember(token.ValueText, node, model),
            "CS0103" => SuggestVisibleName(token.ValueText, position, model),
            "CS0246" => SuggestVisibleTypeName(token.ValueText, position, model),
            "CS1002" => "Add ';' at the end of the statement.",
            _ => null,
        };
    }

    private static string? SuggestMember(string name, SyntaxNode node, SemanticModel model)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var memberAccess = node.FirstAncestorOrSelf<MemberAccessExpressionSyntax>();
        if (memberAccess is null)
        {
            return null;
        }

        var receiverType = model.GetTypeInfo(memberAccess.Expression).Type;
        if (receiverType is null)
        {
            return null;
        }

        var candidates = new List<string>();
        for (var type = receiverType as INamedTypeSymbol; type is not null; type = type.BaseType)
        {
            AddMemberNames(type, candidates);
            foreach (var @interface in type.AllInterfaces)
            {
                AddMemberNames(@interface, candidates);
            }
        }

        var best = Closest(name, candidates);
        return best is null ? null : $"Use '{best}'.";
    }

    private static string? SuggestVisibleName(string name, int position, SemanticModel model)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var candidates = new List<string>();
        foreach (var symbol in model.LookupSymbols(position))
        {
            if (symbol is not INamespaceSymbol && !symbol.IsImplicitlyDeclared && !string.IsNullOrEmpty(symbol.Name))
            {
                candidates.Add(symbol.Name);
            }
        }

        var best = Closest(name, candidates);
        return best is null ? null : $"Use '{best}'.";
    }

    private static string? SuggestVisibleTypeName(string name, int position, SemanticModel model)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var candidates = new List<string>();
        foreach (var symbol in model.LookupSymbols(position))
        {
            if (
                (symbol is INamedTypeSymbol or INamespaceSymbol)
                && !symbol.IsImplicitlyDeclared
                && !string.IsNullOrEmpty(symbol.Name)
            )
            {
                candidates.Add(symbol.Name);
            }
        }

        var best = Closest(name, candidates);
        return best is null ? null : $"Use '{best}'.";
    }

    private static void AddMemberNames(INamedTypeSymbol type, List<string> candidates)
    {
        foreach (var member in type.GetMembers())
        {
            if (!member.IsImplicitlyDeclared && !string.IsNullOrEmpty(member.Name))
            {
                candidates.Add(member.Name);
            }
        }
    }

    private static string? Closest(string target, List<string> candidates)
    {
        var limit = target.Length <= 3 ? 1 : 2;
        string? best = null;
        var bestDistance = int.MaxValue;

        foreach (var candidate in candidates)
        {
            if (string.Equals(candidate, target, StringComparison.Ordinal))
            {
                continue;
            }

            var distance = Distance(target, candidate);
            if (distance > limit)
            {
                continue;
            }

            if (
                distance < bestDistance
                || (distance == bestDistance && (best is null || string.CompareOrdinal(candidate, best) < 0))
            )
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static int Distance(string left, string right)
    {
        var leftLength = left.Length;
        var rightLength = right.Length;
        if (leftLength == 0)
        {
            return rightLength;
        }

        if (rightLength == 0)
        {
            return leftLength;
        }

        var previous = new int[rightLength + 1];
        var current = new int[rightLength + 1];
        for (var column = 0; column <= rightLength; column++)
        {
            previous[column] = column;
        }

        for (var row = 1; row <= leftLength; row++)
        {
            current[0] = row;
            var leftChar = char.ToLowerInvariant(left[row - 1]);
            for (var column = 1; column <= rightLength; column++)
            {
                var rightChar = char.ToLowerInvariant(right[column - 1]);
                var cost = leftChar == rightChar ? 0 : 1;
                current[column] = Math.Min(
                    Math.Min(current[column - 1] + 1, previous[column] + 1),
                    previous[column - 1] + cost
                );
            }

            (previous, current) = (current, previous);
        }

        return previous[rightLength];
    }
}
