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
            CopyModules(modulesDirectory, Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        }

        return new ContentBuildOutcome(
            result.Success,
            result.Success ? 0 : 1,
            effective,
            result.BundleHash,
            result.BundlePath,
            result.Diagnostics);
    }

    /// <summary>Copies module assemblies and their definitions into a game folder.</summary>
    /// <param name="modulesDirectory">The folder holding the module DLLs and optional <c>definitions</c>.</param>
    /// <param name="outputDirectory">The game folder that receives <c>modules</c> and <c>definitions</c>.</param>
    /// <exception cref="DirectoryNotFoundException"><paramref name="modulesDirectory"/> does not exist.</exception>
    private static void CopyModules(string modulesDirectory, string outputDirectory)
    {
        if (!Directory.Exists(modulesDirectory))
        {
            throw new DirectoryNotFoundException($"The modules folder '{modulesDirectory}' does not exist.");
        }

        var modules = Path.Combine(outputDirectory, ModuleFolder.Name);
        Directory.CreateDirectory(modules);
        foreach (var file in Directory.GetFiles(modulesDirectory, "*.dll").Order(StringComparer.Ordinal))
        {
            File.Copy(file, Path.Combine(modules, Path.GetFileName(file)), overwrite: true);
        }

        var definitions = Path.Combine(modulesDirectory, "definitions");
        if (!Directory.Exists(definitions))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(definitions, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(
                outputDirectory,
                "definitions",
                Path.GetRelativePath(definitions, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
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
