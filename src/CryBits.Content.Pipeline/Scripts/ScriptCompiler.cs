using CoreSeverity = CryBits.Core.Diagnostics.DiagnosticSeverity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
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
/// The approved-API check and the reference-assembly setup make mistakes clear, but they are not a
/// security boundary. Only run projects you trust (ADR-074).
/// </para>
/// </remarks>
public sealed class ScriptCompiler
{
    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);

    private static readonly CSharpCompilationOptions CompilationOptions = new(
        OutputKind.DynamicallyLinkedLibrary,
        optimizationLevel: OptimizationLevel.Release,
        checkOverflow: false,
        allowUnsafe: false,
        concurrentBuild: false,
        deterministic: true,
        nullableContextOptions: NullableContextOptions.Disable);

    private readonly ScriptReferenceSet _references;
    private readonly object _gate = new();
    private ImmutableArray<MetadataReference>? _baseReferences;

    /// <summary>Creates a compiler that uses the reference assemblies embedded in the engine.</summary>
    /// <exception cref="InvalidOperationException">
    /// The engine assembly does not contain the bundled reference assemblies.
    /// </exception>
    public ScriptCompiler()
        : this(ScriptReferenceSet.LoadEmbedded())
    {
    }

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
    public ScriptCompilationResult CompileDirectory(string scriptsRoot) =>
        CompileDirectory(scriptsRoot, []);

    /// <summary>Compiles every <c>.cs</c> file under a scripts directory with extra references.</summary>
    /// <param name="scriptsRoot">The directory that holds the game's script files.</param>
    /// <param name="references">Additional assemblies such as the game's script API assembly.</param>
    /// <returns>The compile result, including diagnostics and deterministic assembly bytes.</returns>
    /// <exception cref="ArgumentException"><paramref name="scriptsRoot"/> is blank.</exception>
    public ScriptCompilationResult CompileDirectory(
        string scriptsRoot,
        ImmutableArray<ScriptReferenceAssembly> references)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptsRoot);
        if (!Directory.Exists(scriptsRoot))
        {
            return Failure(
                ScriptDiagnosticCodes.SourceMissing,
                "The scripts directory does not exist.",
                "Create the scripts folder or pass an existing directory.");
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
                "Check the folder permissions and try again.");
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
                sources.Add(new ScriptSource(relativePath, File.ReadAllText(fullPath)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new ScriptCompilationResult(
                    false,
                    [],
                    [
                        new ScriptDiagnostic(
                            ScriptDiagnosticCodes.SourceUnreadable,
                            CoreSeverity.Error,
                            relativePath,
                            0,
                            0,
                            "The script file cannot be read.",
                            "Check the file permissions and try again."),
                    ],
                    false);
            }
        }

        return CompileCore(new ScriptCompilationRequest(sources.ToImmutable())
        {
            References = references.IsDefault ? [] : references,
        });
    }

    private ScriptCompilationResult CompileCore(ScriptCompilationRequest request)
    {
        var missingReference = _references.MissingCoreReference();
        if (missingReference is not null)
        {
            return Failure(
                ScriptDiagnosticCodes.ReferenceMissing,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Script compilation cannot start: {missingReference}."),
                "Rebuild the engine with its bundled reference assemblies, or pass a complete reference set.");
        }

        if (string.IsNullOrWhiteSpace(request.AssemblyName))
        {
            return Failure(
                ScriptDiagnosticCodes.InvalidRequest,
                "The script assembly name is missing.",
                "Set ScriptCompilationRequest.AssemblyName to a non-empty name.");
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

        var baseReferences = GetBaseReferences();
        var metadataReferences = ImmutableArray.CreateBuilder<MetadataReference>(
            baseReferences.Length + additionalReferences.Length);
        metadataReferences.AddRange(baseReferences);
        foreach (var reference in additionalReferences)
        {
            metadataReferences.Add(MetadataReference.CreateFromImage(reference.Image));
        }

        var trees = new List<SyntaxTree>(sources.Length);
        foreach (var (path, text) in sources)
        {
            trees.Add(CSharpSyntaxTree.ParseText(text, ParseOptions, path, Encoding.UTF8));
        }

        var compilation = CSharpCompilation.Create(
            request.AssemblyName,
            trees,
            metadataReferences.ToImmutable(),
            CompilationOptions);

        return Emit(compilation);
    }

    private ScriptCompilationResult Emit(CSharpCompilation compilation)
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

        if (!emitResult.Success && !diagnostics.Exists(static diagnostic => diagnostic.Severity == CoreSeverity.Error))
        {
            diagnostics.Add(new ScriptDiagnostic(
                ScriptDiagnosticCodes.CompilationFailed,
                CoreSeverity.Error,
                string.Empty,
                0,
                0,
                "Script compilation failed without a located compiler error.",
                "Report this as a compiler defect."));
        }

        diagnostics.AddRange(ScriptApiPolicy.Analyze(compilation, models));

        var ordered = OrderDiagnostics(diagnostics);
        var success = emitResult.Success
            && !ordered.Any(static diagnostic => diagnostic.Severity == CoreSeverity.Error);
        if (!success)
        {
            return new ScriptCompilationResult(false, [], ordered, false);
        }

        return new ScriptCompilationResult(
            true,
            ImmutableArray.Create(stream.ToArray()),
            ordered,
            false);
    }

    private static ScriptDiagnostic MapDiagnostic(
        RoslynDiagnostic diagnostic,
        CSharpCompilation compilation,
        Dictionary<SyntaxTree, SemanticModel> models)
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

        var suggestion = diagnostic.Severity == RoslynSeverity.Error
            ? ScriptSuggestionFinder.Suggest(diagnostic, model)
            : null;

        return new ScriptDiagnostic(
            diagnostic.Id,
            diagnostic.Severity == RoslynSeverity.Error ? CoreSeverity.Error : CoreSeverity.Warning,
            filePath,
            line,
            column,
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            suggestion);
    }

    private ImmutableArray<MetadataReference> GetBaseReferences()
    {
        _baseReferences ??= _references.CreateMetadataReferences();
        return _baseReferences.Value;
    }

    private static ScriptCompilationResult? ValidateSources(
        ImmutableArray<ScriptSource> input,
        out ImmutableArray<(string Path, string Text)> sources)
    {
        sources = [];
        if (input.IsDefaultOrEmpty)
        {
            return Failure(
                ScriptDiagnosticCodes.NoSources,
                "No script sources were supplied.",
                "Add a C# .cs file under the game's scripts folder.");
        }

        var diagnostics = new List<ScriptDiagnostic>();
        var normalized = new List<(string Path, string Text)>(input.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in input)
        {
            if (source is null || string.IsNullOrWhiteSpace(source.Path) || source.Text is null)
            {
                diagnostics.Add(new ScriptDiagnostic(
                    ScriptDiagnosticCodes.InvalidSource,
                    CoreSeverity.Error,
                    source?.Path ?? string.Empty,
                    0,
                    0,
                    "A script source needs a non-empty path and source text.",
                    "Pass a ScriptSource with the file path and its source text."));
                continue;
            }

            var path = source.Path.Replace('\\', '/');
            if (!seen.Add(path))
            {
                diagnostics.Add(new ScriptDiagnostic(
                    ScriptDiagnosticCodes.DuplicateSource,
                    CoreSeverity.Error,
                    path,
                    0,
                    0,
                    string.Create(CultureInfo.InvariantCulture, $"The script path '{path}' is supplied more than once."),
                    "Give every script file a unique relative path."));
                continue;
            }

            normalized.Add((path, source.Text));
        }

        if (diagnostics.Count > 0)
        {
            return new ScriptCompilationResult(false, [], OrderDiagnostics(diagnostics), false);
        }

        normalized.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));
        sources = ImmutableArray.CreateRange(normalized);
        return null;
    }

    private static ScriptCompilationResult? ValidateReferences(
        ImmutableArray<ScriptReferenceAssembly> input,
        out ImmutableArray<ScriptReferenceAssembly> references)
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
                diagnostics.Add(new ScriptDiagnostic(
                    ScriptDiagnosticCodes.InvalidReference,
                    CoreSeverity.Error,
                    string.Empty,
                    0,
                    0,
                    "An additional script reference has no assembly image.",
                    "Pass a reference loaded from an existing assembly file."));
            }
        }

        if (diagnostics.Count > 0)
        {
            return new ScriptCompilationResult(false, [], OrderDiagnostics(diagnostics), false);
        }

        var ordered = new ScriptReferenceAssembly[input.Length];
        input.CopyTo(ordered);
        Array.Sort(ordered, static (left, right) => string.CompareOrdinal(left.Name, right.Name));
        references = ImmutableArray.Create(ordered);
        return null;
    }

    private static ImmutableArray<ScriptDiagnostic> OrderDiagnostics(List<ScriptDiagnostic> diagnostics)
    {
        diagnostics.Sort(CompareDiagnostics);
        return ImmutableArray.CreateRange(diagnostics);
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
        int column = 0) =>
        new(
            false,
            [],
            [
                new ScriptDiagnostic(
                    code,
                    CoreSeverity.Error,
                    filePath,
                    line,
                    column,
                    message,
                    suggestion),
            ],
            false);
}
