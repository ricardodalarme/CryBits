using CryBits.Content.Catalogs;
using CryBits.Content.Compiler.Assets;
using CryBits.Content.Compiler.Authoring;
using CryBits.Content.Compiler.Bundles;
using CryBits.Content.Compiler.Diagnostics;
using CryBits.Content.Compiler.Validation;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Compiler;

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
public sealed record ContentCompileRequest(
    string AuthoringRoot,
    string AssetRoot,
    ContentRevision Revision,
    ContentSchemaVersion SchemaVersion,
    bool Strict = true,
    string? OutputPath = null);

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
    string? BundlePath);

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

        var authoring = AuthoringLoader.Load(request.AuthoringRoot, request.AssetRoot, diagnostics);
        if (authoring is null)
        {
            return Failure(request, schemaHash, diagnostics);
        }

        var assets = AssetPipeline.Compile(authoring.Assets, authoring.TextCodepoints, diagnostics);

        var compilation = ContentSnapshotFactory.Build(
            authoring,
            assets.Assets.Select(static asset => asset.Descriptor).ToImmutableArray(),
            request.Revision,
            request.SchemaVersion,
            diagnostics);
        if (compilation is null)
        {
            return Failure(request, schemaHash, diagnostics);
        }

        var report = ContentValidator.Validate(compilation.Snapshot);
        diagnostics.AddRange(report.Diagnostics);

        if (IsBlocked(request.Strict, diagnostics))
        {
            return Failure(request, schemaHash, diagnostics);
        }

        byte[] bytes;
        try
        {
            bytes = ContentBundleAssembler.Assemble(
                compilation,
                assets,
                authoring,
                schemaHash,
                diagnostics.ErrorCount,
                diagnostics.WarningCount,
                request.Strict);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.BundleFailed,
                FormattableString.Invariant($"The bundle cannot be assembled: {exception.Message}"),
                CompileSources.Document("."),
                "Report this as a compiler defect.");
            return Failure(request, schemaHash, diagnostics);
        }

        var bundleHash = ContentHash.From(bytes);
        string? bundlePath = null;
        if (!string.IsNullOrWhiteSpace(request.OutputPath))
        {
            try
            {
                var output = Path.GetFullPath(request.OutputPath);
                var directory = Path.GetDirectoryName(output);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllBytes(output, bytes);
                bundlePath = output;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.WriteFailed,
                    FormattableString.Invariant($"The bundle cannot be written: {exception.Message}"),
                    CompileSources.Output(Path.GetFileName(request.OutputPath)),
                    "Check the output directory permissions and available space.");
                return Failure(request, schemaHash, diagnostics);
            }
        }

        return new ContentCompileResult(
            true,
            request.Revision,
            bundleHash,
            schemaHash,
            diagnostics.ToImmutableSorted(),
            bundlePath);
    }

    /// <summary>Computes the schema identity of a content model version.</summary>
    /// <param name="schemaVersion">The schema version.</param>
    /// <returns>The stable schema hash.</returns>
    /// <remarks>
    /// The hash is text-derived rather than random so every compiler build agrees on the identity of a
    /// schema version. A schema change is therefore a deliberate change to this function's input.
    /// </remarks>
    internal static ContentHash SchemaHash(ContentSchemaVersion schemaVersion) =>
        ContentHash.FromUtf8(
            FormattableString.Invariant($"crybits.content.schema.{schemaVersion.Value}"));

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
                "Set AuthoringRoot to the authored content directory.");
            valid = false;
        }

        if (string.IsNullOrWhiteSpace(request.AssetRoot))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidRequest,
                "The request has no asset root.",
                CompileSources.Document("."),
                "Set AssetRoot to the source asset directory.");
            valid = false;
        }

        if (request.Revision.IsEmpty)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidRequest,
                "The request carries the empty content revision.",
                CompileSources.Document("."),
                "Supply the revision owned by the publisher or editor.");
            valid = false;
        }

        if (request.SchemaVersion.Value <= 0)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidRequest,
                FormattableString.Invariant(
                    $"The schema version {request.SchemaVersion.Value} is not positive."),
                CompileSources.Document("."),
                $"Use a positive schema version, normally {ContentSchemaVersion.Current.Value}.");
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
                $"Strict mode is enabled and the compile produced {diagnostics.WarningCount} warning(s)."),
            CompileSources.Document("."),
            "Fix the warnings or compile with Strict disabled.");
        return true;
    }

    /// <summary>Builds a failed result from the diagnostics collected so far.</summary>
    private static ContentCompileResult Failure(
        ContentCompileRequest request,
        ContentHash schemaHash,
        CompileDiagnosticBag diagnostics) =>
        new(
            false,
            request.Revision,
            ContentHash.Empty,
            schemaHash,
            diagnostics.ToImmutableSorted(),
            null);
}
