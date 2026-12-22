using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Globalization;
using CoreSeverity = CryBits.Core.Diagnostics.DiagnosticSeverity;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// Checks script syntax trees against the approved API policy using resolved symbols.
/// </summary>
/// <remarks>
/// <para>
/// The check runs on Roslyn symbols, not on source text, so an alias, a <c>using static</c>
/// directive, or a fully-qualified name still resolves to the same blocked type or member and is
/// reported at the offending location. Using directives themselves are not errors: only a real
/// use of a blocked symbol is.
/// </para>
/// <para>
/// The policy keeps scripts deterministic and catches mistakes. It is not a security boundary
/// (ADR-074); a determined script can still do harmful things through an approved API.
/// </para>
/// </remarks>
internal static class ScriptApiPolicy
{
    private static readonly BlockedApi Files = new(
        ScriptDiagnosticCodes.BlockedFiles,
        "file access",
        "Remove file access; scripts run inside the server and cannot read or write files.");

    private static readonly BlockedApi Network = new(
        ScriptDiagnosticCodes.BlockedNetwork,
        "network access",
        "Remove network access; scripts cannot open connections.");

    private static readonly BlockedApi Processes = new(
        ScriptDiagnosticCodes.BlockedProcesses,
        "processes",
        "Scripts cannot start or manage processes.");

    private static readonly BlockedApi Reflection = new(
        ScriptDiagnosticCodes.BlockedReflection,
        "reflection or native interop",
        "Remove reflection and native interop; scripts cannot inspect or load assemblies.");

    private static readonly BlockedApi Threads = new(
        ScriptDiagnosticCodes.BlockedThreads,
        "threads, tasks, or timers",
        "Remove threads, tasks, and timers; scripts run on the server tick.");

    private static readonly BlockedApi Time = new(
        ScriptDiagnosticCodes.BlockedTime,
        "wall-clock time",
        "Use the event tick instead of reading the clock or starting a timer.");

    private static readonly BlockedApi Random = new(
        ScriptDiagnosticCodes.BlockedRandom,
        "System.Random",
        "Use the engine's deterministic random API instead of System.Random.");

    private static readonly BlockedApi FloatingPoint = new(
        ScriptDiagnosticCodes.BlockedFloatingPoint,
        "floating-point or decimal numbers",
        "Use integer arithmetic instead of float, double, or decimal.");

    /// <summary>Finds every blocked API use in the compilation's syntax trees.</summary>
    /// <param name="compilation">The script compilation.</param>
    /// <param name="models">The semantic model cache shared with the diagnostic pass.</param>
    /// <returns>The blocked-API diagnostics in syntax order; the caller orders them globally.</returns>
    internal static IEnumerable<ScriptDiagnostic> Analyze(
        CSharpCompilation compilation,
        Dictionary<SyntaxTree, SemanticModel> models)
    {
        var diagnostics = new List<ScriptDiagnostic>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (!models.TryGetValue(tree, out var model))
            {
                model = compilation.GetSemanticModel(tree);
                models[tree] = model;
            }

            AnalyzeTree(tree, model, diagnostics);
        }

        return diagnostics;
    }

    private static void AnalyzeTree(
        SyntaxTree tree,
        SemanticModel model,
        List<ScriptDiagnostic> diagnostics)
    {
        var root = tree.GetRoot();
        var candidates = new List<Candidate>();

        foreach (var node in root.DescendantNodes(static node => node is not UsingDirectiveSyntax))
        {
            if (node.Span.IsEmpty)
            {
                continue;
            }

            var symbol = model.GetSymbolInfo(node).Symbol;
            var hit = ClassifySymbol(symbol);
            if (hit is null)
            {
                var type = model.GetTypeInfo(node).Type;
                hit = ClassifyType(type);
            }

            if (hit is not null)
            {
                candidates.Add(new Candidate(node.Span.Start, node.Span.End, hit.Value, node));
            }
        }

        candidates.Sort(static (left, right) =>
        {
            var result = left.Start.CompareTo(right.Start);
            return result != 0 ? result : left.End.CompareTo(right.End);
        });

        var index = 0;
        while (index < candidates.Count)
        {
            var cluster = new CandidateCluster(candidates[index]);
            index++;
            while (index < candidates.Count && candidates[index].Start < cluster.End)
            {
                cluster.Add(candidates[index]);
                index++;
            }

            diagnostics.Add(ToDiagnostic(tree, cluster.Chosen));
        }
    }

    private static ScriptDiagnostic ToDiagnostic(SyntaxTree tree, Candidate candidate)
    {
        var location = candidate.Node.GetLocation();
        var span = location.GetLineSpan();
        var path = span.Path;
        if (string.IsNullOrEmpty(path))
        {
            path = tree.FilePath;
        }

        return new ScriptDiagnostic(
            candidate.Classification.Api.Code,
            CoreSeverity.Error,
            path,
            span.StartLinePosition.Line + 1,
            span.StartLinePosition.Character + 1,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Scripts must not use {candidate.Classification.Api.Rule}: '{candidate.Classification.Display}'."),
            candidate.Classification.Api.Suggestion);
    }

    private static Classification? ClassifySymbol(ISymbol? symbol)
    {
        if (symbol is IAliasSymbol alias)
        {
            symbol = alias.Target;
        }

        if (symbol is null or INamespaceSymbol)
        {
            return null;
        }

        if (symbol is ITypeSymbol type)
        {
            return ClassifyType(type);
        }

        var containingType = symbol.ContainingType;
        if (containingType is not null)
        {
            var namespaceName = NamespaceOf(containingType);
            if (NamespaceIs(namespaceName, "System")
                && string.Equals(containingType.Name, "Environment", StringComparison.Ordinal)
                && (string.Equals(symbol.Name, "TickCount", StringComparison.Ordinal)
                    || string.Equals(symbol.Name, "TickCount64", StringComparison.Ordinal)))
            {
                return new Classification(Time, Display(symbol));
            }

            var containingHit = ClassifyNamedType(containingType);
            if (containingHit is not null)
            {
                return new Classification(containingHit.Value, Display(symbol));
            }

            ITypeSymbol? resultType = symbol switch
            {
                IMethodSymbol method => method.ReturnType,
                IPropertySymbol property => property.Type,
                IFieldSymbol field => field.Type,
                IEventSymbol @event => @event.Type,
                _ => null,
            };

            var resultHit = FindBlockedType(resultType);
            if (resultHit is not null)
            {
                return new Classification(resultHit.Value.Api, Display(symbol));
            }
        }

        return null;
    }

    private static Classification? ClassifyType(ITypeSymbol? type)
    {
        var hit = FindBlockedType(type);
        return hit is null ? null : new Classification(hit.Value.Api, Display(type!));
    }

    private static Classification? FindBlockedType(ITypeSymbol? type)
    {
        if (type is null or IErrorTypeSymbol or ITypeParameterSymbol or IDynamicTypeSymbol)
        {
            return null;
        }

        if (type is IArrayTypeSymbol array)
        {
            return FindBlockedType(array.ElementType);
        }

        if (type is IPointerTypeSymbol pointer)
        {
            return FindBlockedType(pointer.PointedAtType);
        }

        if (type is not INamedTypeSymbol named)
        {
            return null;
        }

        var namedHit = ClassifyNamedType(named);
        if (namedHit is not null)
        {
            return new Classification(namedHit.Value, Display(named));
        }

        foreach (var argument in named.TypeArguments)
        {
            var argumentHit = FindBlockedType(argument);
            if (argumentHit is not null)
            {
                return argumentHit;
            }
        }

        if (named.IsTupleType)
        {
            foreach (var element in named.TupleElements)
            {
                var elementHit = FindBlockedType(element.Type);
                if (elementHit is not null)
                {
                    return elementHit;
                }
            }
        }

        return null;
    }

    private static BlockedApi? ClassifyNamedType(INamedTypeSymbol named)
    {
        var namespaceName = NamespaceOf(named);

        if (NamespaceIsOrChild(namespaceName, "System.IO"))
        {
            return Files;
        }

        if (NamespaceIsOrChild(namespaceName, "System.Net"))
        {
            return Network;
        }

        if (NamespaceIsOrChild(namespaceName, "System.Reflection")
            || NamespaceIsOrChild(namespaceName, "System.Runtime.InteropServices")
            || NamespaceIsOrChild(namespaceName, "System.Runtime.Loader"))
        {
            return Reflection;
        }

        if (NamespaceIsOrChild(namespaceName, "System.Threading")
            || NamespaceIsOrChild(namespaceName, "System.Timers"))
        {
            return Threads;
        }

        if (NamespaceIs(namespaceName, "System"))
        {
            return named.Name switch
            {
                "Type" or "Activator" => Reflection,
                "Random" => Random,
                "DateTime" or "DateTimeOffset" or "TimeZoneInfo" or "TimeProvider" => Time,
                "Single" or "Double" or "Decimal" or "Half" => FloatingPoint,
                _ => null,
            };
        }

        if (NamespaceIs(namespaceName, "System.Diagnostics"))
        {
            if (string.Equals(named.Name, "Stopwatch", StringComparison.Ordinal))
            {
                return Time;
            }

            if (named.Name.StartsWith("Process", StringComparison.Ordinal))
            {
                return Processes;
            }
        }

        return null;
    }

    private static string NamespaceOf(ITypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } containing
            ? containing.ToDisplayString()
            : string.Empty;

    private static bool NamespaceIs(string namespaceName, string expected) =>
        string.Equals(namespaceName, expected, StringComparison.Ordinal);

    private static bool NamespaceIsOrChild(string namespaceName, string root) =>
        string.Equals(namespaceName, root, StringComparison.Ordinal)
        || namespaceName.StartsWith(root + ".", StringComparison.Ordinal);

    private static string Display(ISymbol symbol) =>
        symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

    private readonly record struct BlockedApi(string Code, string Rule, string Suggestion);

    private readonly record struct Classification(BlockedApi Api, string Display);

    private readonly record struct Candidate(int Start, int End, Classification Classification, SyntaxNode Node);

    private struct CandidateCluster
    {
        internal CandidateCluster(Candidate first)
        {
            End = first.End;
            Chosen = first;
        }

        internal int End { get; private set; }

        internal Candidate Chosen { get; private set; }

        internal void Add(Candidate candidate)
        {
            if (candidate.End > End)
            {
                End = candidate.End;
            }

            var candidateLength = candidate.End - candidate.Start;
            var chosenLength = Chosen.End - Chosen.Start;
            if (candidateLength < chosenLength
                || (candidateLength == chosenLength
                    && (candidate.Start < Chosen.Start
                        || (candidate.Start == Chosen.Start
                            && string.CompareOrdinal(candidate.Classification.Display, Chosen.Classification.Display) < 0))))
            {
                Chosen = candidate;
            }
        }
    }
}
