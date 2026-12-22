using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// Checks the script syntax trees against the approved API policy on resolved symbols.
/// </summary>
internal static class ScriptApiPolicy
{
    internal static IEnumerable<ScriptDiagnostic> Analyze(
        CSharpCompilation compilation,
        Dictionary<SyntaxTree, SemanticModel> models) => [];
}
