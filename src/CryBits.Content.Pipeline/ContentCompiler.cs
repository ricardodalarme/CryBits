using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Assets;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Bundles;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline;

/// <summary>
/// One request to compile an authoring workspace into a deterministic content bundle.
/// </summary>
/// <param name="AuthoringRoot">
/// The directory that holds <c>rules.json</c> and the <c>definitions</c>, <c>maps</c>,
/// <c>localization</c>, <c>ui</c>, and <c>assets.json</c> authoring documents.
/// </param>
/// <param name="AssetRoot">The directory that source assets are resolved against.</param>
/// <param name="Revision">
/// The publication revision the bundle belongs to. The compiler never invents one; an empty revision
/// is a request error.
/// </param>
/// <param name="SchemaVersion">The content model version the workspace is authored against.</param>
/// <param name="Strict">
/// When <see langword="true"/>, a warning blocks bundle emission. When <see langword="false"/>,
/// warnings are reported in the result and the bundle is still written.
/// </param>
/// <param name="OutputPath">
/// The optional bundle output path. When absent, the compiler still builds and hashes the bundle but
/// does not write it; <see cref="ContentCompileResult.BundlePath"/> is then <see langword="null"/>.
/// </param>
/// <param name="Effects">
/// The effect registry that recognizes authored discriminators and serializes custom effects, or
/// <see langword="null"/> for <see cref="ContentVocabulary.BuiltIn"/>.
/// </param>
/// <param name="Overlays">
/// Folders whose <c>definitions/&lt;kind&gt;/*.json</c> and <c>localization/*.json</c> documents are compiled together with
/// the authoring root's, such as the content a module brings, or <see langword="null"/> for none.
/// </param>
/// <param name="ModuleDefinitionTypes">
/// The definition types the game's modules register. Their <c>definitions/&lt;name&gt;/*.json</c> files are
/// checked and put in the bundle, and a folder no module reads is refused. <see langword="null"/> when the
/// caller does not load modules: those folders are then left out.
/// </param>
public sealed record ContentCompileRequest(
    string AuthoringRoot,
    string AssetRoot,
    ContentRevision Revision,
    ContentSchemaVersion SchemaVersion,
    bool Strict = true,
    string? OutputPath = null,
    ContentVocabulary? Effects = null,
    IReadOnlyList<string>? Overlays = null,
    IReadOnlyList<Type>? ModuleDefinitionTypes = null
);

/// <summary>The outcome of one deterministic content compile.</summary>
/// <param name="Success">Whether the bundle was emitted.</param>
/// <param name="Revision">The revision the compile ran against.</param>
/// <param name="BundleHash">
/// The SHA-256 identity of the serialized bundle, or <see cref="ContentHash.Empty"/> when no bundle was
/// emitted.
/// </param>
/// <param name="SchemaHash">The identity of the content schema the bundle was compiled against.</param>
/// <param name="Diagnostics">Every diagnostic, ordered errors first, then by code, source, and message.</param>
/// <param name="BundlePath">The path the bundle was written to, or <see langword="null"/>.</param>
public sealed record ContentCompileResult(
    bool Success,
    ContentRevision Revision,
    ContentHash BundleHash,
    ContentHash SchemaHash,
    ImmutableArray<Diagnostic> Diagnostics,
    string? BundlePath
);

/// <summary>
/// Compiles an authoring workspace and its source assets into one deterministic content bundle.
/// </summary>
/// <remarks>
/// <para>
/// The compiler is a build tool: it may read files, rasterize fonts, pack atlases, and write the
/// bundle. The runtime content model stays pure, and every value the compile produces is a function of
/// the authoring bytes, the asset bytes, and the supplied revision. There is no wall clock, no
/// unseeded randomness, no culture-dependent formatting, and no absolute path in the output.
/// </para>
/// <para>
/// Invalid content never throws. A missing file, malformed JSON, duplicate identity, missing asset, or
/// failed font glyph becomes a structured <c>content.compile.*</c> diagnostic. An error blocks bundle
/// emission; a warning is reported and blocks only in strict mode.
/// </para>
/// </remarks>
public static class ContentCompiler
{
    /// <summary>Compiles one workspace.</summary>
    /// <param name="request">The compile request.</param>
    /// <returns>The compile result, including every diagnostic the pass produced.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    public static ContentCompileResult Compile(ContentCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var diagnostics = new CompileDiagnosticBag();
        var schemaHash = SchemaHash(request.SchemaVersion);

        if (!ValidateRequest(request, diagnostics))
        {
            return Failure(request, schemaHash, diagnostics);
        }

        try
        {
            ProjectSettings.Read(request.AuthoringRoot);
        }
        catch (Exception exception)
            when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                exception.Message,
                CompileSources.Document(ProjectSettings.FileName),
                "Fix the file, or remove it for a desktop game."
            );
        }

        LoadedAuthoring? authoring;
        AssetSection assets;
        ContentSnapshot? snapshot;
        try
        {
            authoring = AuthoringLoader.Load(
                request.AuthoringRoot,
                request.AssetRoot,
                diagnostics,
                request.Effects ?? ContentVocabulary.BuiltIn,
                request.Overlays
            );
            if (authoring is null)
            {
                return Failure(request, schemaHash, diagnostics);
            }

            assets = AssetPipeline.Compile(authoring.Assets, authoring.TextCodepoints, diagnostics);

            snapshot = ContentSnapshotFactory.Build(
                authoring,
                [.. assets.Assets.Select(static asset => asset.Descriptor)],
                request.Revision,
                request.SchemaVersion,
                diagnostics
            );
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.BundleFailed,
                "The authoring workspace or its assets cannot be compiled.",
                CompileSources.Document("."),
                "Report this as a compiler defect."
            );
            return Failure(request, schemaHash, diagnostics);
        }

        if (snapshot is null)
        {
            return Failure(request, schemaHash, diagnostics);
        }

        if (request.ModuleDefinitionTypes is { } moduleTypes)
        {
            snapshot = ModuleDefinitionCompiler.Compile(
                [request.AuthoringRoot, .. request.Overlays ?? []],
                moduleTypes,
                snapshot,
                diagnostics
            );
        }

        var report = ContentValidator.Validate(snapshot, request.Effects ?? ContentVocabulary.BuiltIn);
        diagnostics.AddRange(report.Diagnostics);

        if (IsBlocked(request.Strict, diagnostics))
        {
            return Failure(request, schemaHash, diagnostics);
        }

        // Counts are taken from the deduplicated, canonically ordered diagnostics so the metadata
        // section is policy-independent: strict mode never changes a single bundle byte.
        var orderedDiagnostics = diagnostics.ToImmutableSorted();
        var errorCount = SeverityCount(orderedDiagnostics, DiagnosticSeverity.Error);
        var warningCount = SeverityCount(orderedDiagnostics, DiagnosticSeverity.Warning);

        byte[] bytes;
        try
        {
            bytes = ContentBundleAssembler.Assemble(
                snapshot,
                assets,
                authoring,
                schemaHash,
                errorCount,
                warningCount,
                request.Effects ?? ContentVocabulary.BuiltIn
            );
        }
        catch (BundleSectionTooLargeException exception)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.BundleFailed,
                FormattableString.Invariant(
                    $"The '{exception.SectionName}' section is {exception.Length} bytes, above the {exception.Limit}-byte bundle section limit."
                ),
                CompileSources.Document("."),
                "Reduce the section content or raise the bundle format limit deliberately."
            );
            return Failure(request, schemaHash, diagnostics);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.BundleFailed,
                "The bundle cannot be assembled.",
                CompileSources.Document("."),
                "Report this as a compiler defect."
            );
            return Failure(request, schemaHash, diagnostics);
        }

        var bundleHash = ContentHash.From(bytes);
        string? bundlePath = null;
        if (!string.IsNullOrWhiteSpace(request.OutputPath))
        {
            try
            {
                bundlePath = WriteAtomic(request.OutputPath, bytes);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.WriteFailed,
                    "The bundle cannot be written.",
                    CompileSources.Output(Path.GetFileName(request.OutputPath)),
                    "Check the output directory permissions and available space."
                );
                return Failure(request, schemaHash, diagnostics);
            }
        }

        return new ContentCompileResult(
            true,
            request.Revision,
            bundleHash,
            schemaHash,
            diagnostics.ToImmutableSorted(),
            bundlePath
        );
    }

    /// <summary>Computes the schema identity of a content model version.</summary>
    /// <param name="schemaVersion">The schema version.</param>
    /// <returns>The stable schema hash.</returns>
    /// <remarks>
    /// The hash is text-derived rather than random so every compiler build agrees on the identity of a
    /// schema version. A schema change is therefore a deliberate change to this function's input.
    /// </remarks>
    internal static ContentHash SchemaHash(ContentSchemaVersion schemaVersion) =>
        ContentSchemaIdentity.Compute(schemaVersion);

    /// <summary>Counts the diagnostics of one severity in an already-ordered sequence.</summary>
    private static int SeverityCount(ImmutableArray<Diagnostic> diagnostics, DiagnosticSeverity severity)
    {
        var count = 0;
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity == severity)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Writes the bundle through a temporary sibling file and an atomic rename.</summary>
    /// <param name="outputPath">The requested output path.</param>
    /// <param name="bytes">The bundle bytes.</param>
    /// <returns>The absolute path the bundle was moved to.</returns>
    /// <remarks>
    /// A partially written bundle must never be observable, because a content service could read it as
    /// a published revision. The temporary file lives beside the target on the same volume, and it is
    /// removed when the rename fails.
    /// </remarks>
    private static string WriteAtomic(string outputPath, byte[] bytes)
    {
        var output = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(output);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = output + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, output, overwrite: true);
            return output;
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                    // A leftover temporary file is overwritten by the next compile.
                }
                catch (UnauthorizedAccessException)
                {
                    // A leftover temporary file is overwritten by the next compile.
                }
            }
        }
    }

    /// <summary>Validates the request fields that are caller errors rather than content problems.</summary>
    private static bool ValidateRequest(ContentCompileRequest request, CompileDiagnosticBag diagnostics)
    {
        var valid = true;
        if (string.IsNullOrWhiteSpace(request.AuthoringRoot))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidRequest,
                "The request has no authoring root.",
                CompileSources.Document("."),
                "Set AuthoringRoot to the authored content directory."
            );
            valid = false;
        }

        if (string.IsNullOrWhiteSpace(request.AssetRoot))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidRequest,
                "The request has no asset root.",
                CompileSources.Document("."),
                "Set AssetRoot to the source asset directory."
            );
            valid = false;
        }

        if (request.Revision.IsEmpty)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidRequest,
                "The request carries the empty content revision.",
                CompileSources.Document("."),
                "Supply the revision owned by the publisher or editor."
            );
            valid = false;
        }

        if (request.SchemaVersion.Value <= 0)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidRequest,
                FormattableString.Invariant($"The schema version {request.SchemaVersion.Value} is not positive."),
                CompileSources.Document("."),
                $"Use a positive schema version, normally {ContentSchemaVersion.Current.Value}."
            );
            valid = false;
        }
        else if (request.SchemaVersion != ContentSchemaVersion.Current)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidRequest,
                FormattableString.Invariant(
                    $"The schema version {request.SchemaVersion.Value} is not implemented by this compiler; only version {ContentSchemaVersion.Current.Value} is."
                ),
                CompileSources.Document("."),
                $"Compile against schema version {ContentSchemaVersion.Current.Value}."
            );
            valid = false;
        }

        return valid;
    }

    /// <summary>Determines whether diagnostics block bundle emission.</summary>
    private static bool IsBlocked(bool strict, CompileDiagnosticBag diagnostics)
    {
        if (diagnostics.HasErrors)
        {
            return true;
        }

        if (!strict || diagnostics.WarningCount == 0)
        {
            return false;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.StrictWarning,
            FormattableString.Invariant(
                $"Strict mode is enabled and the compile produced {diagnostics.WarningCount} warning(s)."
            ),
            CompileSources.Document("."),
            "Fix the warnings or compile with Strict disabled."
        );
        return true;
    }

    /// <summary>Builds a failed result from the diagnostics collected so far.</summary>
    private static ContentCompileResult Failure(
        ContentCompileRequest request,
        ContentHash schemaHash,
        CompileDiagnosticBag diagnostics
    ) => new(false, request.Revision, ContentHash.Empty, schemaHash, diagnostics.ToImmutableSorted(), null);
}
