using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynDiagnostic = Microsoft.CodeAnalysis.Diagnostic;
using RoslynSeverity = Microsoft.CodeAnalysis.DiagnosticSeverity;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// Compiles the C# files in a game's <c>scripts</c> folder with Roslyn, without needing the .NET SDK.
/// </summary>
/// <remarks>
/// <para>
/// The compiler is a long-lived service: the editor and the command line tool create one instance
/// and reuse it. Reference assemblies come from <see cref="ScriptReferenceSet"/> (embedded by
/// default), syntax trees and metadata references are kept between compiles, and an identical
/// request returns the previous result with <see cref="ScriptCompilationResult.FromCache"/> set.
/// </para>
/// <para>
/// The output is deterministic: sources are normalized and sorted by path, compilation is
/// deterministic release mode with no debug information, and no wall clock, culture, or random
/// value enters the emitted bytes. The same source and reference images produce the same assembly
/// bytes on every machine.
/// </para>
/// <para>
/// The compiler never loads the emitted assembly. It returns bytes; loading them is the caller's
/// explicit decision when the server starts.
/// </para>
/// <para>
/// The reference assemblies embedded in the engine come from the targeting pack on the build
/// machine, so determinism is per built engine: the same build inputs produce the same images,
/// while a different targeting pack version is a different build. Roslyn is not trim- or
/// Native-AOT-safe; hosts that load scripts cannot use Native AOT (ADR-074).
/// </para>
/// <para>
/// The approved-API check and the reference-assembly setup make mistakes clear, but they are not a
/// security boundary. Only run projects you trust (ADR-074).
/// </para>
/// </remarks>
public sealed class ScriptCompiler
{
    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(
        LanguageVersion.Latest
    );

    private static readonly CSharpCompilationOptions CompilationOptions = new(
        OutputKind.DynamicallyLinkedLibrary,
        optimizationLevel: OptimizationLevel.Release,
        checkOverflow: false,
        allowUnsafe: false,
        concurrentBuild: false,
        deterministic: true,
        nullableContextOptions: NullableContextOptions.Disable
    );

    private readonly ScriptReferenceSet _references;
    private readonly Lock _gate = new();
    private ImmutableArray<MetadataReference>? _baseReferences;
    private string? _baseKey;
    private string? _additionalKey;
    private ImmutableArray<MetadataReference>? _combinedReferences;
    private PreviousCompilation? _previous;
    private string? _cachedFingerprint;
    private ScriptCompilationResult? _cachedResult;

    /// <summary>Creates a compiler that uses the reference assemblies embedded in the engine.</summary>
    /// <exception cref="InvalidOperationException">
    /// The engine assembly does not contain the bundled reference assemblies.
    /// </exception>
    public ScriptCompiler()
        : this(ScriptReferenceSet.LoadEmbedded()) { }

    /// <summary>Creates a compiler over an explicit reference set.</summary>
    /// <param name="references">The framework reference assemblies scripts compile against.</param>
    /// <exception cref="ArgumentNullException"><paramref name="references"/> is <see langword="null"/>.</exception>
    public ScriptCompiler(ScriptReferenceSet references)
    {
        ArgumentNullException.ThrowIfNull(references);
        _references = references;
    }

    /// <summary>Compiles the supplied script sources.</summary>
    /// <param name="request">The compile request.</param>
    /// <returns>The compile result, including diagnostics and deterministic assembly bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    public ScriptCompilationResult Compile(ScriptCompilationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return CompileCore(request);
        }
    }

    /// <summary>Compiles every <c>.cs</c> file under a scripts directory.</summary>
    /// <param name="scriptsRoot">The directory that holds the game's script files.</param>
    /// <returns>The compile result, including diagnostics and deterministic assembly bytes.</returns>
    /// <exception cref="ArgumentException"><paramref name="scriptsRoot"/> is blank.</exception>
    public ScriptCompilationResult CompileDirectory(string scriptsRoot) => CompileDirectory(scriptsRoot, []);

    /// <summary>Compiles every <c>.cs</c> file under a scripts directory with extra references.</summary>
    /// <param name="scriptsRoot">The directory that holds the game's script files.</param>
    /// <param name="references">Additional assemblies such as the game's script API assembly.</param>
    /// <returns>The compile result, including diagnostics and deterministic assembly bytes.</returns>
    /// <exception cref="ArgumentException"><paramref name="scriptsRoot"/> is blank.</exception>
    public ScriptCompilationResult CompileDirectory(
        string scriptsRoot,
        ImmutableArray<ScriptReferenceAssembly> references
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptsRoot);
        if (!Directory.Exists(scriptsRoot))
        {
            return Failure(
                ScriptDiagnosticCodes.SourceMissing,
                "The scripts directory does not exist.",
                "Create the scripts folder or pass an existing directory."
            );
        }

        var files = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories))
            {
                files.Add(file);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failure(
                ScriptDiagnosticCodes.SourceUnreadable,
                "The scripts directory cannot be read.",
                "Check the folder permissions and try again."
            );
        }

        var sources = ImmutableArray.CreateBuilder<ScriptSource>(files.Count);
        var relativePaths = new List<(string FullPath, string RelativePath)>(files.Count);
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(scriptsRoot, file).Replace('\\', '/');
            relativePaths.Add((file, relative));
        }

        relativePaths.Sort(static (left, right) => string.CompareOrdinal(left.RelativePath, right.RelativePath));
        foreach (var (fullPath, relativePath) in relativePaths)
        {
            try
            {
                // A string literal that spans lines takes the file's line endings, which differ per checkout.
                var text = File.ReadAllText(fullPath).Replace("\r\n", "\n", StringComparison.Ordinal);
                sources.Add(new ScriptSource(relativePath, text));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new ScriptCompilationResult(
                    false,
                    [],
                    [
                        new ScriptDiagnostic(
                            ScriptDiagnosticCodes.SourceUnreadable,
                            Core.Diagnostics.DiagnosticSeverity.Error,
                            relativePath,
                            0,
                            0,
                            "The script file cannot be read.",
                            "Check the file permissions and try again."
                        ),
                    ],
                    false
                );
            }
        }

        var request = new ScriptCompilationRequest(sources.ToImmutable())
        {
            References = references.IsDefault ? [] : references,
        };
        lock (_gate)
        {
            return CompileCore(request);
        }
    }

    private ScriptCompilationResult CompileCore(ScriptCompilationRequest request)
    {
        var missingReference = _references.MissingCoreReference();
        if (missingReference is not null)
        {
            return Failure(
                ScriptDiagnosticCodes.ReferenceMissing,
                string.Create(CultureInfo.InvariantCulture, $"Script compilation cannot start: {missingReference}."),
                "Rebuild the engine with its bundled reference assemblies, or pass a complete reference set."
            );
        }

        if (string.IsNullOrWhiteSpace(request.AssemblyName))
        {
            return Failure(
                ScriptDiagnosticCodes.InvalidRequest,
                "The script assembly name is missing.",
                "Set ScriptCompilationRequest.AssemblyName to a non-empty name."
            );
        }

        var sourceValidation = ValidateSources(request.Sources, out var sources);
        if (sourceValidation is not null)
        {
            return sourceValidation;
        }

        var referenceValidation = ValidateReferences(request.References, out var additionalReferences);
        if (referenceValidation is not null)
        {
            return referenceValidation;
        }

        _baseKey ??= ComputeBaseKey();
        var additionalKey = ComputeAdditionalKey(additionalReferences);
        var fingerprint = ComputeFingerprint(request.AssemblyName, sources, _baseKey, additionalKey);
        if (_cachedResult is not null && string.Equals(_cachedFingerprint, fingerprint, StringComparison.Ordinal))
        {
            return _cachedResult.WithFromCache();
        }

        var metadataReferences = GetMetadataReferences(additionalReferences, additionalKey);
        var trees = GetTrees(sources);
        var referenceKey = string.Concat(_baseKey, "|", additionalKey);
        var compilation = CreateCompilation(request.AssemblyName, referenceKey, trees, metadataReferences);

        var result = Emit(compilation, additionalReferences);
        _previous = new PreviousCompilation(referenceKey, request.AssemblyName, trees, compilation);
        _cachedFingerprint = fingerprint;
        _cachedResult = result;
        return result;
    }

    private CSharpCompilation CreateCompilation(
        string assemblyName,
        string referenceKey,
        ImmutableArray<CachedTree> trees,
        ImmutableArray<MetadataReference> metadataReferences
    )
    {
        var previous = _previous;
        if (
            previous is not null
            && string.Equals(previous.ReferenceKey, referenceKey, StringComparison.Ordinal)
            && string.Equals(previous.AssemblyName, assemblyName, StringComparison.Ordinal)
            && SamePaths(previous.Trees, trees)
        )
        {
            var compilation = previous.Compilation;
            for (var index = 0; index < trees.Length; index++)
            {
                var oldTree = previous.Trees[index].Tree;
                var newTree = trees[index].Tree;
                if (!ReferenceEquals(oldTree, newTree))
                {
                    compilation = compilation.ReplaceSyntaxTree(oldTree, newTree);
                }
            }

            return compilation;
        }

        var orderedTrees = new SyntaxTree[trees.Length];
        for (var index = 0; index < trees.Length; index++)
        {
            orderedTrees[index] = trees[index].Tree;
        }

        return CSharpCompilation.Create(assemblyName, orderedTrees, metadataReferences, CompilationOptions);
    }

    private ImmutableArray<CachedTree> GetTrees(ImmutableArray<(string Path, string Text)> sources)
    {
        var previous = _previous;
        Dictionary<string, CachedTree>? previousByPath = null;
        if (previous is not null)
        {
            previousByPath = new Dictionary<string, CachedTree>(previous.Trees.Length, StringComparer.Ordinal);
            foreach (var tree in previous.Trees)
            {
                previousByPath[tree.Path] = tree;
            }
        }

        var builder = ImmutableArray.CreateBuilder<CachedTree>(sources.Length);
        foreach (var (path, text) in sources)
        {
            if (
                previousByPath is not null
                && previousByPath.TryGetValue(path, out var cached)
                && string.Equals(cached.Text, text, StringComparison.Ordinal)
            )
            {
                builder.Add(cached);
                continue;
            }

            var tree = CSharpSyntaxTree.ParseText(text, ParseOptions, path, Encoding.UTF8);
            builder.Add(new CachedTree(path, text, tree));
        }

        return builder.ToImmutable();
    }

    private static ScriptCompilationResult Emit(
        CSharpCompilation compilation,
        ImmutableArray<ScriptReferenceAssembly> additionalReferences
    )
    {
        using var stream = new MemoryStream();
        var emitResult = compilation.Emit(stream);
        var diagnostics = new List<ScriptDiagnostic>();
        var models = new Dictionary<SyntaxTree, SemanticModel>();

        foreach (var diagnostic in emitResult.Diagnostics)
        {
            if (diagnostic.Severity is not (RoslynSeverity.Error or RoslynSeverity.Warning))
            {
                continue;
            }

            diagnostics.Add(MapDiagnostic(diagnostic, compilation, models));
        }

        if (
            !emitResult.Success
            && !diagnostics.Exists(static diagnostic =>
                diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error
            )
        )
        {
            diagnostics.Add(
                new ScriptDiagnostic(
                    ScriptDiagnosticCodes.CompilationFailed,
                    Core.Diagnostics.DiagnosticSeverity.Error,
                    string.Empty,
                    0,
                    0,
                    "Script compilation failed without a located compiler error.",
                    "Report this as a compiler defect."
                )
            );
        }

        diagnostics.AddRange(ScriptApiPolicy.Analyze(compilation, models, additionalReferences));

        var ordered = OrderDiagnostics(diagnostics);
        var success =
            emitResult.Success
            && !ordered.Any(static diagnostic => diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error);
        if (!success)
        {
            return new ScriptCompilationResult(false, [], ordered, false);
        }

        return new ScriptCompilationResult(true, ImmutableArray.Create(stream.ToArray()), ordered, false);
    }

    private static ScriptDiagnostic MapDiagnostic(
        RoslynDiagnostic diagnostic,
        CSharpCompilation compilation,
        Dictionary<SyntaxTree, SemanticModel> models
    )
    {
        var filePath = string.Empty;
        var line = 0;
        var column = 0;
        SemanticModel? model = null;
        if (diagnostic.Location.IsInSource)
        {
            var span = diagnostic.Location.GetLineSpan();
            filePath = span.Path;
            if (string.IsNullOrEmpty(filePath) && diagnostic.Location.SourceTree is not null)
            {
                filePath = diagnostic.Location.SourceTree.FilePath;
            }

            line = span.StartLinePosition.Line + 1;
            column = span.StartLinePosition.Character + 1;

            var tree = diagnostic.Location.SourceTree;
            if (tree is not null)
            {
                if (!models.TryGetValue(tree, out model))
                {
                    model = compilation.GetSemanticModel(tree);
                    models[tree] = model;
                }
            }
        }

        var suggestion =
            diagnostic.Severity == RoslynSeverity.Error ? ScriptSuggestionFinder.Suggest(diagnostic, model) : null;

        return new ScriptDiagnostic(
            diagnostic.Id,
            diagnostic.Severity == RoslynSeverity.Error
                ? Core.Diagnostics.DiagnosticSeverity.Error
                : Core.Diagnostics.DiagnosticSeverity.Warning,
            filePath,
            line,
            column,
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            suggestion
        );
    }

    private ImmutableArray<MetadataReference> GetMetadataReferences(
        ImmutableArray<ScriptReferenceAssembly> additionalReferences,
        string additionalKey
    )
    {
        if (_combinedReferences is not null && string.Equals(_additionalKey, additionalKey, StringComparison.Ordinal))
        {
            return _combinedReferences.Value;
        }

        _baseReferences ??= _references.CreateMetadataReferences();
        var builder = ImmutableArray.CreateBuilder<MetadataReference>(
            _baseReferences.Value.Length + additionalReferences.Length
        );
        builder.AddRange(_baseReferences.Value);
        foreach (var reference in additionalReferences)
        {
            builder.Add(MetadataReference.CreateFromImage(reference.Image));
        }

        var combined = builder.ToImmutable();
        _additionalKey = additionalKey;
        _combinedReferences = combined;
        return combined;
    }

    private string ComputeBaseKey()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendString(hash, "CryBits.ScriptReferences.v1");
        AppendInt32(hash, _references.Assemblies.Length);
        foreach (var assembly in _references.Assemblies)
        {
            AppendString(hash, assembly.Name);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string ComputeAdditionalKey(ImmutableArray<ScriptReferenceAssembly> references)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendString(hash, "CryBits.ScriptReferences.Additional.v1");
        AppendInt32(hash, references.Length);
        foreach (var reference in references)
        {
            AppendString(hash, reference.Name);
            AppendInt32(hash, reference.Image.Length);
            hash.AppendData(reference.Image.AsSpan());
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string ComputeFingerprint(
        string assemblyName,
        ImmutableArray<(string Path, string Text)> sources,
        string baseKey,
        string additionalKey
    )
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendString(hash, "CryBits.ScriptCompiler.v1");
        AppendString(hash, assemblyName);
        AppendString(hash, baseKey);
        AppendString(hash, additionalKey);
        AppendInt32(hash, sources.Length);
        foreach (var (path, text) in sources)
        {
            AppendString(hash, path);
            AppendString(hash, text);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void AppendString(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        AppendInt32(hash, bytes.Length);
        hash.AppendData(bytes);
    }

    private static void AppendInt32(IncrementalHash hash, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        hash.AppendData(buffer);
    }

    private static bool SamePaths(ImmutableArray<CachedTree> left, ImmutableArray<CachedTree> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!string.Equals(left[index].Path, right[index].Path, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static ScriptCompilationResult? ValidateSources(
        ImmutableArray<ScriptSource> input,
        out ImmutableArray<(string Path, string Text)> sources
    )
    {
        sources = [];
        if (input.IsDefaultOrEmpty)
        {
            return Failure(
                ScriptDiagnosticCodes.NoSources,
                "No script sources were supplied.",
                "Add a C# .cs file under the game's scripts folder."
            );
        }

        var diagnostics = new List<ScriptDiagnostic>();
        var normalized = new List<(string Path, string Text)>(input.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in input)
        {
            if (source is null || string.IsNullOrWhiteSpace(source.Path) || source.Text is null)
            {
                diagnostics.Add(
                    new ScriptDiagnostic(
                        ScriptDiagnosticCodes.InvalidSource,
                        Core.Diagnostics.DiagnosticSeverity.Error,
                        source?.Path ?? string.Empty,
                        0,
                        0,
                        "A script source needs a non-empty path and source text.",
                        "Pass a ScriptSource with the file path and its source text."
                    )
                );
                continue;
            }

            var path = source.Path.Replace('\\', '/');
            if (!seen.Add(path))
            {
                diagnostics.Add(
                    new ScriptDiagnostic(
                        ScriptDiagnosticCodes.DuplicateSource,
                        Core.Diagnostics.DiagnosticSeverity.Error,
                        path,
                        0,
                        0,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"The script path '{path}' is supplied more than once."
                        ),
                        "Give every script file a unique relative path."
                    )
                );
                continue;
            }

            normalized.Add((path, source.Text));
        }

        if (diagnostics.Count > 0)
        {
            return new ScriptCompilationResult(false, [], OrderDiagnostics(diagnostics), false);
        }

        normalized.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));
        sources = [.. normalized];
        return null;
    }

    private static ScriptCompilationResult? ValidateReferences(
        ImmutableArray<ScriptReferenceAssembly> input,
        out ImmutableArray<ScriptReferenceAssembly> references
    )
    {
        references = [];
        if (input.IsDefaultOrEmpty)
        {
            return null;
        }

        var diagnostics = new List<ScriptDiagnostic>();
        foreach (var reference in input)
        {
            if (reference is null || reference.Image.IsDefaultOrEmpty)
            {
                diagnostics.Add(
                    new ScriptDiagnostic(
                        ScriptDiagnosticCodes.InvalidReference,
                        Core.Diagnostics.DiagnosticSeverity.Error,
                        string.Empty,
                        0,
                        0,
                        "An additional script reference has no assembly image.",
                        "Pass a reference loaded from an existing assembly file."
                    )
                );
                continue;
            }

            if (string.IsNullOrWhiteSpace(reference.Name))
            {
                diagnostics.Add(
                    new ScriptDiagnostic(
                        ScriptDiagnosticCodes.InvalidReference,
                        Core.Diagnostics.DiagnosticSeverity.Error,
                        string.Empty,
                        0,
                        0,
                        "An additional script reference has no name.",
                        "Name the reference after its assembly file."
                    )
                );
            }
        }

        if (diagnostics.Count > 0)
        {
            return new ScriptCompilationResult(false, [], OrderDiagnostics(diagnostics), false);
        }

        var ordered = new ScriptReferenceAssembly[input.Length];
        input.CopyTo(ordered);
        Array.Sort(ordered, CompareReferences);

        var kept = new List<ScriptReferenceAssembly>(ordered.Length);
        var index = 0;
        while (index < ordered.Length)
        {
            var groupEnd = index + 1;
            while (
                groupEnd < ordered.Length
                && string.Equals(ordered[groupEnd].Name, ordered[index].Name, StringComparison.Ordinal)
            )
            {
                groupEnd++;
            }

            var conflict = false;
            for (var candidate = index + 1; candidate < groupEnd; candidate++)
            {
                if (!SameImage(ordered[index].Image, ordered[candidate].Image))
                {
                    conflict = true;
                    break;
                }
            }

            if (conflict)
            {
                diagnostics.Add(
                    new ScriptDiagnostic(
                        ScriptDiagnosticCodes.InvalidReference,
                        Core.Diagnostics.DiagnosticSeverity.Error,
                        string.Empty,
                        0,
                        0,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Two script references named '{ordered[index].Name}' have different assembly images."
                        ),
                        "Pass one image for each reference name."
                    )
                );
            }
            else if (!ContainsImage(kept, ordered[index].Image))
            {
                kept.Add(ordered[index]);
            }

            index = groupEnd;
        }

        if (diagnostics.Count > 0)
        {
            return new ScriptCompilationResult(false, [], OrderDiagnostics(diagnostics), false);
        }

        references = [.. kept];
        return null;
    }

    private static bool SameImage(ImmutableArray<byte> left, ImmutableArray<byte> right) =>
        left.Length == right.Length && left.AsSpan().SequenceEqual(right.AsSpan());

    private static bool ContainsImage(List<ScriptReferenceAssembly> references, ImmutableArray<byte> image)
    {
        foreach (var reference in references)
        {
            if (SameImage(reference.Image, image))
            {
                return true;
            }
        }

        return false;
    }

    private static int CompareReferences(ScriptReferenceAssembly left, ScriptReferenceAssembly right)
    {
        var result = string.CompareOrdinal(left.Name, right.Name);
        if (result != 0)
        {
            return result;
        }

        result = left.Image.Length.CompareTo(right.Image.Length);
        return result != 0 ? result : left.Image.AsSpan().SequenceCompareTo(right.Image.AsSpan());
    }

    private static ImmutableArray<ScriptDiagnostic> OrderDiagnostics(List<ScriptDiagnostic> diagnostics)
    {
        diagnostics.Sort(CompareDiagnostics);
        return [.. diagnostics];
    }

    private static int CompareDiagnostics(ScriptDiagnostic left, ScriptDiagnostic right)
    {
        var result = string.CompareOrdinal(left.FilePath, right.FilePath);
        if (result != 0)
        {
            return result;
        }

        result = left.Line.CompareTo(right.Line);
        if (result != 0)
        {
            return result;
        }

        result = left.Column.CompareTo(right.Column);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Code, right.Code);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Message, right.Message);
        return result != 0 ? result : string.CompareOrdinal(left.Suggestion, right.Suggestion);
    }

    private static ScriptCompilationResult Failure(
        string code,
        string message,
        string? suggestion,
        string filePath = "",
        int line = 0,
        int column = 0
    ) =>
        new(
            false,
            [],
            [
                new ScriptDiagnostic(
                    code,
                    Core.Diagnostics.DiagnosticSeverity.Error,
                    filePath,
                    line,
                    column,
                    message,
                    suggestion
                ),
            ],
            false
        );

    private readonly record struct CachedTree(string Path, string Text, SyntaxTree Tree);

    private sealed record PreviousCompilation(
        string ReferenceKey,
        string AssemblyName,
        ImmutableArray<CachedTree> Trees,
        CSharpCompilation Compilation
    );
}
