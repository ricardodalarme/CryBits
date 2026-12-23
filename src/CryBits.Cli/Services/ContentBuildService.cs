using CryBits.Content;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Contracts.Modules;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Cli.Services;

/// <summary>The outcome of a local validate or build command.</summary>
/// <param name="Success">Whether the command succeeded.</param>
/// <param name="ExitCode">The process exit code.</param>
/// <param name="Revision">The revision the build used, when one was supplied.</param>
/// <param name="BundleHash">The bundle hash, or empty.</param>
/// <param name="BundlePath">The written bundle path, or <see langword="null"/> for validate.</param>
/// <param name="Diagnostics">The compiler diagnostics.</param>
public sealed record ContentBuildOutcome(
    bool Success,
    int ExitCode,
    ContentRevision Revision,
    ContentHash BundleHash,
    string? BundlePath,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// Runs the W2-F compiler for the CLI without contacting a server.
/// </summary>
/// <remarks>
/// <para>
/// <c>validate</c> compiles without writing a bundle and succeeds when there is no error. Warnings are
/// reported but do not fail validation. <c>build</c> is strict: a warning blocks bundle emission.
/// </para>
/// <para>
/// The service is stateless and constructor-injected; the CLI has no static globals.
/// </para>
/// </remarks>
public sealed class ContentBuildService
{
    /// <summary>The bundle file inside a built game folder.</summary>
    public const string GameBundleFileName = "content.cbz";

    /// <summary>Validates an authoring root.</summary>
    /// <param name="authoringRoot">The directory holding <c>rules.json</c> and the authoring folders.</param>
    /// <param name="assetRoot">The directory source asset paths resolve against.</param>
    /// <param name="revision">The revision to validate under, or empty to allocate a temporary one.</param>
    /// <returns>The outcome.</returns>
    public ContentBuildOutcome Validate(string authoringRoot, string assetRoot, ContentRevision revision)
    {
        var effective = revision.IsEmpty ? ContentRevision.New() : revision;
        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                authoringRoot,
                assetRoot,
                effective,
                ContentSchemaVersion.Current,
                Strict: false));

        var success = result.Success;
        return new ContentBuildOutcome(
            success,
            success ? 0 : 1,
            effective,
            result.BundleHash,
            null,
            result.Diagnostics);
    }

    /// <summary>Builds a deterministic bundle to a file.</summary>
    /// <param name="authoringRoot">The authoring root.</param>
    /// <param name="assetRoot">The asset root.</param>
    /// <param name="outputPath">The bundle output path.</param>
    /// <param name="revision">The revision the bundle declares, or empty to allocate one.</param>
    /// <param name="modulesDirectory">
    /// A folder of module assemblies to copy into the game folder's <c>modules</c> folder, or
    /// <see langword="null"/> to copy none. A <c>definitions</c> folder inside it is copied into the game
    /// folder's <c>definitions</c> folder.
    /// </param>
    /// <returns>The outcome.</returns>
    public ContentBuildOutcome Build(
        string authoringRoot,
        string assetRoot,
        string outputPath,
        ContentRevision revision,
        string? modulesDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        // An output without an extension names the game folder that the server and client load.
        if (Directory.Exists(outputPath) || !Path.HasExtension(outputPath))
        {
            outputPath = Path.Combine(outputPath, GameBundleFileName);
        }

        var effective = revision.IsEmpty ? ContentRevision.New() : revision;
        if (modulesDirectory is not null && !Directory.Exists(modulesDirectory))
        {
            return new ContentBuildOutcome(
                false,
                1,
                effective,
                ContentHash.Empty,
                null,
                [new Diagnostic(
                    "cli.modules.missing",
                    DiagnosticSeverity.Error,
                    $"The modules folder '{modulesDirectory}' does not exist.",
                    "modules")]);
        }

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                authoringRoot,
                assetRoot,
                effective,
                ContentSchemaVersion.Current,
                Strict: true,
                OutputPath: outputPath));

        if (result.Success && modulesDirectory is not null)
        {
            if (CopyModules(modulesDirectory, Path.GetDirectoryName(Path.GetFullPath(outputPath))!) is { } failure)
            {
                return new ContentBuildOutcome(
                    false,
                    1,
                    effective,
                    result.BundleHash,
                    result.BundlePath,
                    [.. result.Diagnostics, failure]);
            }
        }

        return new ContentBuildOutcome(
            result.Success,
            result.Success ? 0 : 1,
            effective,
            result.BundleHash,
            result.BundlePath,
            result.Diagnostics);
    }

    /// <summary>Replaces a game folder's module outputs from a module source folder.</summary>
    /// <param name="modulesDirectory">The folder holding the module DLLs and optional <c>definitions</c>.</param>
    /// <param name="outputDirectory">The game folder that receives <c>modules</c> and <c>definitions</c>.</param>
    /// <returns>A diagnostic when the copy failed, or <see langword="null"/> on success.</returns>
    private static Diagnostic? CopyModules(string modulesDirectory, string outputDirectory)
    {
        var staging = Path.Combine(outputDirectory, ".modules-staging");
        try
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }

            var stagedModules = Directory.CreateDirectory(Path.Combine(staging, ModuleFolder.Name)).FullName;
            foreach (var file in Directory.GetFiles(modulesDirectory, "*.dll").Order(StringComparer.Ordinal))
            {
                File.Copy(file, Path.Combine(stagedModules, Path.GetFileName(file)), overwrite: true);
            }

            var stagedDefinitions = Path.Combine(staging, "definitions");
            var sourceDefinitions = Path.Combine(modulesDirectory, "definitions");
            if (Directory.Exists(sourceDefinitions))
            {
                foreach (var file in Directory.GetFiles(sourceDefinitions, "*.json", SearchOption.AllDirectories)
                    .Order(StringComparer.Ordinal))
                {
                    var target = Path.Combine(
                        stagedDefinitions,
                        Path.GetRelativePath(sourceDefinitions, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target, overwrite: true);
                }
            }

            ReplaceDirectory(stagedModules, Path.Combine(outputDirectory, ModuleFolder.Name));
            ReplaceDirectory(stagedDefinitions, Path.Combine(outputDirectory, "definitions"));
            return null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or DirectoryNotFoundException or ArgumentException)
        {
            return new Diagnostic(
                "cli.modules.copy_failed",
                DiagnosticSeverity.Error,
                $"The modules folder '{modulesDirectory}' could not be copied: {exception.Message}",
                "modules");
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The staging folder is disposable; a failed cleanup must not hide the real outcome.
            }
        }
    }

    private static void ReplaceDirectory(string staged, string target)
    {
        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }
        else if (File.Exists(target))
        {
            File.Delete(target);
        }

        if (Directory.Exists(staged))
        {
            Directory.Move(staged, target);
        }
    }

    /// <summary>Returns the default asset root for an authoring root.</summary>
    /// <param name="authoringRoot">The authoring root.</param>
    /// <returns>The sibling <c>assets</c> directory when present, otherwise the authoring root.</returns>
    public static string DefaultAssetRoot(string authoringRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authoringRoot);
        var inside = Path.Combine(authoringRoot, "assets");
        if (Directory.Exists(inside))
        {
            return inside;
        }

        var sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(authoringRoot)) ?? ".", "assets");
        return Directory.Exists(sibling) ? sibling : authoringRoot;
    }

    /// <summary>Returns <see langword="true"/> when any diagnostic is an error.</summary>
    /// <param name="diagnostics">The diagnostics to inspect.</param>
    /// <returns><see langword="true"/> when the list contains an error.</returns>
    public static bool HasErrors(IReadOnlyList<Diagnostic> diagnostics) =>
        diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
