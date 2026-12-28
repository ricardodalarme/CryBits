using System.Collections.Immutable;
using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// Checks script syntax trees against the approved API allowlist using resolved symbols.
/// </summary>
/// <remarks>
/// <para>
/// The check runs on Roslyn symbols, not on source text, so an alias, a <c>using static</c>
/// directive, or a fully-qualified name still resolves to the same type or member and is reported
/// at the offending location. Using directives themselves are not errors: only a real use of a
/// symbol is.
/// </para>
/// <para>
/// The policy is an allowlist: script source types, types from the supplied script API
/// assemblies, and a small vetted subset of .NET are approved. Everything else is rejected,
/// including types and members reached indirectly through return values, parameter types, generic
/// arguments, and implicit conversions.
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
        "Remove file access; scripts run inside the server and cannot read or write files."
    );

    private static readonly BlockedApi Network = new(
        ScriptDiagnosticCodes.BlockedNetwork,
        "network access",
        "Remove network access; scripts cannot open connections."
    );

    private static readonly BlockedApi Processes = new(
        ScriptDiagnosticCodes.BlockedProcesses,
        "processes",
        "Scripts cannot start, manage, or end processes."
    );

    private static readonly BlockedApi Reflection = new(
        ScriptDiagnosticCodes.BlockedReflection,
        "reflection, dynamic binding, or native interop",
        "Remove reflection and native interop; scripts cannot inspect or load assemblies."
    );

    private static readonly BlockedApi Threads = new(
        ScriptDiagnosticCodes.BlockedThreads,
        "threads, tasks, or timers",
        "Remove threads, tasks, and timers; scripts run on the server tick."
    );

    private static readonly BlockedApi Time = new(
        ScriptDiagnosticCodes.BlockedTime,
        "wall-clock time",
        "Use the event tick instead of reading the clock or starting a timer."
    );

    private static readonly BlockedApi Random = new(
        ScriptDiagnosticCodes.BlockedRandom,
        "nondeterministic random or hash APIs",
        "Use the engine's deterministic random API or derive values from the event."
    );

    private static readonly BlockedApi FloatingPoint = new(
        ScriptDiagnosticCodes.BlockedFloatingPoint,
        "floating-point or decimal numbers",
        "Use integer arithmetic instead of float, double, or decimal."
    );

    private static readonly BlockedApi Unapproved = new(
        ScriptDiagnosticCodes.BlockedUnapprovedApi,
        "an unapproved API",
        "Use the script API or an approved .NET type; see the script API reference."
    );

    private static readonly BlockedApi Dynamic = new(
        ScriptDiagnosticCodes.BlockedDynamic,
        "dynamic binding",
        "Use a concrete type instead of dynamic."
    );

    private static readonly BlockedApi Culture = new(
        ScriptDiagnosticCodes.BlockedUnapprovedApi,
        "culture-dependent text operations",
        "Use ToUpperInvariant, ToLowerInvariant or string.CompareOrdinal."
    );

    private static readonly BlockedApi OffTick = new(
        ScriptDiagnosticCodes.BlockedReflection,
        "finalizers or extern members",
        "Remove it; script code runs only when an event calls it."
    );

    private static readonly ImmutableHashSet<string> AllowedNamespaces = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "System.Collections.Generic",
        "System.Text"
    );

    private static readonly ImmutableHashSet<string> AllowedTypes = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "System.Object",
        "System.Void",
        "System.String",
        "System.Boolean",
        "System.Char",
        "System.SByte",
        "System.Byte",
        "System.Int16",
        "System.UInt16",
        "System.Int32",
        "System.UInt32",
        "System.Int64",
        "System.UInt64",
        "System.Int128",
        "System.UInt128",
        "System.IntPtr",
        "System.UIntPtr",
        "System.Math",
        "System.BitConverter",
        "System.Convert",
        "System.Guid",
        "System.Array",
        "System.Enum",
        "System.Attribute",
        "System.Nullable",
        "System.ValueType",
        "System.Span",
        "System.ReadOnlySpan",
        "System.Memory",
        "System.ReadOnlyMemory",
        "System.Index",
        "System.Range",
        "System.Func",
        "System.Action",
        "System.Predicate",
        "System.Comparison",
        "System.Converter",
        "System.Tuple",
        "System.ValueTuple",
        "System.IComparable",
        "System.IEquatable",
        "System.IFormattable",
        "System.IDisposable",
        "System.ICloneable",
        "System.Exception",
        "System.ArgumentException",
        "System.ArgumentNullException",
        "System.ArgumentOutOfRangeException",
        "System.InvalidOperationException",
        "System.NotSupportedException",
        "System.FormatException",
        "System.OverflowException",
        "System.Linq.Enumerable",
        "System.Linq.IGrouping",
        "System.Linq.ILookup",
        "System.Linq.IOrderedEnumerable",
        "System.Numerics.BigInteger"
    );

    /// <summary>Finds every blocked API use in the compilation's syntax trees.</summary>
    /// <param name="compilation">The script compilation.</param>
    /// <param name="models">The semantic model cache shared with the diagnostic pass.</param>
    /// <param name="additionalReferences">The script API references supplied for this compile.</param>
    /// <returns>The blocked-API diagnostics in syntax order; the caller orders them globally.</returns>
    internal static IEnumerable<ScriptDiagnostic> Analyze(
        CSharpCompilation compilation,
        Dictionary<SyntaxTree, SemanticModel> models,
        ImmutableArray<ScriptReferenceAssembly> additionalReferences
    )
    {
        var context = new PolicyContext(compilation, CreateAdditionalAssemblies(additionalReferences));
        var diagnostics = new List<ScriptDiagnostic>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (!models.TryGetValue(tree, out var model))
            {
                model = compilation.GetSemanticModel(tree);
                models[tree] = model;
            }

            AnalyzeTree(tree, model, context, diagnostics);
        }

        return diagnostics;
    }

    private static void AnalyzeTree(
        SyntaxTree tree,
        SemanticModel model,
        PolicyContext context,
        List<ScriptDiagnostic> diagnostics
    )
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
            var hit = ClassifySymbol(symbol, context);
            if (hit is null)
            {
                var typeInfo = model.GetTypeInfo(node);
                hit = ClassifyType(typeInfo.Type, context) ?? ClassifyType(typeInfo.ConvertedType, context);
            }

            if (
                node is DestructorDeclarationSyntax
                || (node is MemberDeclarationSyntax member && member.Modifiers.Any(SyntaxKind.ExternKeyword))
                || (node is LocalFunctionStatementSyntax local && local.Modifiers.Any(SyntaxKind.ExternKeyword))
            )
            {
                var declared = model.GetDeclaredSymbol(node);
                hit = new Classification(OffTick, declared is null ? node.Kind().ToString() : Display(declared));
            }

            if (hit is not null)
            {
                candidates.Add(new Candidate(node.Span.Start, node.Span.End, hit.Value, node));
            }
        }

        candidates.Sort(
            static (left, right) =>
            {
                var result = left.Start.CompareTo(right.Start);
                return result != 0 ? result : left.End.CompareTo(right.End);
            }
        );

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
            Core.Diagnostics.DiagnosticSeverity.Error,
            path,
            span.StartLinePosition.Line + 1,
            span.StartLinePosition.Character + 1,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Scripts must not use {candidate.Classification.Api.Rule}: '{candidate.Classification.Display}'."
            ),
            candidate.Classification.Api.Suggestion
        );
    }

    private static Classification? ClassifySymbol(ISymbol? symbol, PolicyContext context)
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
            return ClassifyType(type, context);
        }

        var containingType = symbol.ContainingType;
        if (containingType is null)
        {
            return null;
        }

        var namespaceName = NamespaceOf(containingType);
        if (
            NamespaceIs(namespaceName, "System")
            && string.Equals(containingType.Name, "Environment", StringComparison.Ordinal)
        )
        {
            if (
                string.Equals(symbol.Name, "TickCount", StringComparison.Ordinal)
                || string.Equals(symbol.Name, "TickCount64", StringComparison.Ordinal)
            )
            {
                return new Classification(Time, Display(symbol));
            }

            if (
                string.Equals(symbol.Name, "Exit", StringComparison.Ordinal)
                || string.Equals(symbol.Name, "FailFast", StringComparison.Ordinal)
            )
            {
                return new Classification(Processes, Display(symbol));
            }

            return new Classification(Unapproved, Display(symbol));
        }

        if (
            NamespaceIs(namespaceName, "System")
            && string.Equals(containingType.Name, "Guid", StringComparison.Ordinal)
            && (
                string.Equals(symbol.Name, "NewGuid", StringComparison.Ordinal)
                || string.Equals(symbol.Name, "CreateVersion7", StringComparison.Ordinal)
            )
        )
        {
            return new Classification(Random, Display(symbol));
        }

        // Object and string hashes differ on every run; a script's own override is its own business.
        if (
            symbol is IMethodSymbol { Name: "GetHashCode" }
            && !context.IsScriptAssembly(containingType.ContainingAssembly)
        )
        {
            return new Classification(Random, Display(symbol));
        }

        if (
            symbol.Name == "Shuffle"
            && NamespaceIs(namespaceName, "System.Linq")
            && string.Equals(containingType.Name, "Enumerable", StringComparison.Ordinal)
        )
        {
            return new Classification(Random, Display(symbol));
        }

        if (
            containingType.SpecialType == SpecialType.System_String
            && symbol.Name is "ToUpper" or "ToLower" or "Compare" or "CompareTo"
        )
        {
            return new Classification(Culture, Display(symbol));
        }

        var containingHit = FindBlockedType(containingType, context);
        if (containingHit is not null)
        {
            return new Classification(containingHit.Value, Display(symbol));
        }

        if (symbol is IMethodSymbol method)
        {
            var returnHit = FindBlockedType(method.ReturnType, context);
            if (returnHit is not null)
            {
                return new Classification(returnHit.Value, Display(symbol));
            }

            foreach (var parameter in method.Parameters)
            {
                var parameterHit = FindBlockedType(parameter.Type, context);
                if (parameterHit is not null)
                {
                    return new Classification(parameterHit.Value, Display(symbol));
                }
            }

            foreach (var typeArgument in method.TypeArguments)
            {
                var typeArgumentHit = FindBlockedType(typeArgument, context);
                if (typeArgumentHit is not null)
                {
                    return new Classification(typeArgumentHit.Value, Display(symbol));
                }
            }

            return null;
        }

        var resultType = symbol switch
        {
            IPropertySymbol property => property.Type,
            IFieldSymbol field => field.Type,
            IEventSymbol @event => @event.Type,
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            _ => null,
        };

        var resultHit = FindBlockedType(resultType, context);
        if (resultHit is not null)
        {
            return new Classification(resultHit.Value, Display(symbol));
        }

        if (symbol is IPropertySymbol indexer)
        {
            foreach (var parameter in indexer.Parameters)
            {
                var parameterHit = FindBlockedType(parameter.Type, context);
                if (parameterHit is not null)
                {
                    return new Classification(parameterHit.Value, Display(symbol));
                }
            }
        }

        return null;
    }

    private static Classification? ClassifyType(ITypeSymbol? type, PolicyContext context)
    {
        var hit = FindBlockedType(type, context);
        return hit is null ? null : new Classification(hit.Value, Display(type!));
    }

    private static BlockedApi? FindBlockedType(ITypeSymbol? type, PolicyContext context)
    {
        if (type is null or IErrorTypeSymbol or ITypeParameterSymbol)
        {
            return null;
        }

        if (type is IDynamicTypeSymbol)
        {
            return Dynamic;
        }

        if (type is IArrayTypeSymbol array)
        {
            return FindBlockedType(array.ElementType, context);
        }

        if (type is IPointerTypeSymbol pointer)
        {
            return FindBlockedType(pointer.PointedAtType, context);
        }

        if (type is not INamedTypeSymbol named)
        {
            return null;
        }

        var namedHit = ClassifyNamedType(named, context);
        if (namedHit is not null)
        {
            return namedHit;
        }

        if (named.ContainingType is not null)
        {
            var containingHit = FindBlockedType(named.ContainingType, context);
            if (containingHit is not null)
            {
                return containingHit;
            }
        }

        foreach (var argument in named.TypeArguments)
        {
            var argumentHit = FindBlockedType(argument, context);
            if (argumentHit is not null)
            {
                return argumentHit;
            }
        }

        if (named.IsTupleType)
        {
            foreach (var element in named.TupleElements)
            {
                var elementHit = FindBlockedType(element.Type, context);
                if (elementHit is not null)
                {
                    return elementHit;
                }
            }
        }

        return null;
    }

    private static BlockedApi? ClassifyNamedType(INamedTypeSymbol named, PolicyContext context)
    {
        var namespaceName = NamespaceOf(named);
        var simpleName = SimpleName(named);
        var fullName = FullName(named);

        if (NamespaceIsOrChild(namespaceName, "System.IO"))
        {
            return Files;
        }

        if (NamespaceIsOrChild(namespaceName, "System.Net"))
        {
            return Network;
        }

        if (
            NamespaceIsOrChild(namespaceName, "System.Reflection")
            || NamespaceIsOrChild(namespaceName, "System.Runtime.InteropServices")
            || NamespaceIsOrChild(namespaceName, "System.Runtime.Loader")
            || NamespaceIsOrChild(namespaceName, "System.Linq.Expressions")
        )
        {
            return Reflection;
        }

        if (NamespaceIsOrChild(namespaceName, "System.Threading") || NamespaceIsOrChild(namespaceName, "System.Timers"))
        {
            return Threads;
        }

        if (NamespaceIsOrChild(namespaceName, "System.Xml"))
        {
            return Unapproved;
        }

        if (NamespaceIsOrChild(namespaceName, "Microsoft.CSharp"))
        {
            return Dynamic;
        }

        if (
            NamespaceIsOrChild(namespaceName, "System.Numerics")
            && !string.Equals(fullName, "System.Numerics.BigInteger", StringComparison.Ordinal)
        )
        {
            return FloatingPoint;
        }

        if (NamespaceIs(namespaceName, "System.Diagnostics"))
        {
            if (string.Equals(simpleName, "Stopwatch", StringComparison.Ordinal))
            {
                return Time;
            }

            if (simpleName.StartsWith("Process", StringComparison.Ordinal))
            {
                return Processes;
            }

            if (string.Equals(simpleName, "FileVersionInfo", StringComparison.Ordinal))
            {
                return Files;
            }

            if (string.Equals(simpleName, "Debugger", StringComparison.Ordinal))
            {
                return Reflection;
            }

            return Unapproved;
        }

        if (NamespaceIsOrChild(namespaceName, "System.Security.Cryptography"))
        {
            if (simpleName is "RandomNumberGenerator" or "RNGCryptoServiceProvider")
            {
                return Random;
            }

            if (simpleName.StartsWith("X509", StringComparison.Ordinal))
            {
                return Files;
            }

            return Unapproved;
        }

        if (NamespaceIs(namespaceName, "System"))
        {
            switch (simpleName)
            {
                case "Type":
                case "Activator":
                case "AppDomain":
                case "Delegate":
                case "MulticastDelegate":
                    return Reflection;
                case "Random":
                case "HashCode":
                    return Random;
                case "DateTime":
                case "DateTimeOffset":
                case "TimeZoneInfo":
                case "TimeProvider":
                case "Environment":
                    return Time;
                case "Single":
                case "Double":
                case "Decimal":
                case "Half":
                case "MathF":
                    return FloatingPoint;
            }
        }

        if (context.IsScriptAssembly(named.ContainingAssembly))
        {
            return null;
        }

        if (AllowedNamespaces.Contains(namespaceName) || AllowedTypes.Contains(fullName))
        {
            return null;
        }

        return Unapproved;
    }

    private static ImmutableHashSet<string> CreateAdditionalAssemblies(
        ImmutableArray<ScriptReferenceAssembly> references
    )
    {
        if (references.IsDefaultOrEmpty)
        {
            return [];
        }

        var builder = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            if (reference is null || string.IsNullOrWhiteSpace(reference.Name))
            {
                continue;
            }

            var displayName = NormalizeAssemblyName(reference.Name);
            if (!IsFrameworkAssemblyName(displayName))
            {
                builder.Add(displayName);
            }

            var metadataName = ReadAssemblyName(reference.Image);
            if (metadataName is not null && !IsFrameworkAssemblyName(metadataName))
            {
                builder.Add(metadataName);
            }
        }

        return builder.ToImmutable();
    }

    private static string? ReadAssemblyName(ImmutableArray<byte> image)
    {
        try
        {
            using var stream = new MemoryStream([.. image], writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return null;
            }

            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                return null;
            }

            return reader.GetString(reader.GetAssemblyDefinition().Name);
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    private static string NormalizeAssemblyName(string referenceName)
    {
        var name = referenceName;
        var separator = name.LastIndexOfAny(['/', '\\']);
        if (separator >= 0)
        {
            name = name[(separator + 1)..];
        }

        return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    private static bool IsFrameworkAssemblyName(string name) =>
        string.Equals(name, "System", StringComparison.Ordinal)
        || string.Equals(name, "mscorlib", StringComparison.Ordinal)
        || string.Equals(name, "netstandard", StringComparison.Ordinal)
        || name.StartsWith("System.", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.", StringComparison.Ordinal);

    private static string NamespaceOf(ITypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } containing
            ? containing.ToDisplayString()
            : string.Empty;

    private static string SimpleName(INamedTypeSymbol named)
    {
        var name = named.Name;
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        return tick >= 0 ? name[..tick] : name;
    }

    private static string FullName(INamedTypeSymbol named)
    {
        var name = SimpleName(named);
        var namespaceName = NamespaceOf(named);
        return string.IsNullOrEmpty(namespaceName) ? name : string.Concat(namespaceName, ".", name);
    }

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

    private readonly struct PolicyContext
    {
        internal PolicyContext(CSharpCompilation compilation, ImmutableHashSet<string> additionalAssemblies)
        {
            Compilation = compilation;
            AdditionalAssemblies = additionalAssemblies;
        }

        internal CSharpCompilation Compilation { get; }

        internal ImmutableHashSet<string> AdditionalAssemblies { get; }

        internal bool IsScriptAssembly(IAssemblySymbol? assembly)
        {
            if (assembly is null)
            {
                return false;
            }

            if (SymbolEqualityComparer.Default.Equals(assembly, Compilation.Assembly))
            {
                return true;
            }

            return !IsFrameworkAssemblyName(assembly.Name) && AdditionalAssemblies.Contains(assembly.Name);
        }
    }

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
            if (
                candidateLength < chosenLength
                || (
                    candidateLength == chosenLength
                    && (
                        candidate.Start < Chosen.Start
                        || (
                            candidate.Start == Chosen.Start
                            && string.CompareOrdinal(candidate.Classification.Display, Chosen.Classification.Display)
                                < 0
                        )
                    )
                )
            )
            {
                Chosen = candidate;
            }
        }
    }
}
