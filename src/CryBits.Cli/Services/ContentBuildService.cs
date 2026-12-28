using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Interface;
using CryBits.Content.Pipeline;
using CryBits.Contracts.Modules;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;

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
    IReadOnlyList<Diagnostic> Diagnostics
);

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

    /// <summary>Validates an authoring root, including the effects of its <c>modules/*.dll</c>.</summary>
    /// <param name="authoringRoot">The directory holding <c>rules.json</c> and the authoring folders.</param>
    /// <param name="assetRoot">The directory source asset paths resolve against.</param>
    /// <param name="revision">The revision to validate under, or empty to allocate a temporary one.</param>
    /// <returns>The outcome.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public ContentBuildOutcome Validate(string authoringRoot, string assetRoot, ContentRevision revision)
    {
        var effective = revision.IsEmpty ? ContentRevision.New() : revision;
        if (
            !TryLoadModules(
                Path.Combine(authoringRoot, ModuleFolder.Name),
                out var effects,
                out var types,
                out var broken
            )
        )
        {
            return Failed(effective, broken);
        }

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                authoringRoot,
                assetRoot,
                effective,
                ContentSchemaVersion.Current,
                Strict: false,
                Effects: effects,
                ModuleDefinitionTypes: types
            )
        );

        var success = result.Success;
        return new ContentBuildOutcome(
            success,
            success ? 0 : 1,
            effective,
            result.BundleHash,
            null,
            result.Diagnostics
        );
    }
#pragma warning restore CA1822

    /// <summary>Builds a deterministic bundle to a file.</summary>
    /// <param name="authoringRoot">The authoring root.</param>
    /// <param name="assetRoot">The asset root.</param>
    /// <param name="outputPath">The bundle output path.</param>
    /// <param name="revision">The revision the bundle declares, or empty to allocate one.</param>
    /// <param name="modulesDirectory">
    /// A folder of module assemblies to copy into the game folder's <c>modules</c> folder, or
    /// <see langword="null"/> for the authoring root's own <c>modules/*.dll</c>. In a folder given here,
    /// <c>definitions</c> and <c>localization</c> files are compiled with the game's content into the bundle.
    /// The module assemblies run with full trust while the game is built.
    /// </param>
    /// <returns>The outcome.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public ContentBuildOutcome Build(
        string authoringRoot,
        string assetRoot,
        string outputPath,
        ContentRevision revision,
        string? modulesDirectory = null
    )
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
            return Failed(
                effective,
                new Diagnostic(
                    "cli.modules.missing",
                    DiagnosticSeverity.Error,
                    $"The modules folder '{modulesDirectory}' does not exist.",
                    "modules"
                )
            );
        }

        var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        string? source;
        try
        {
            // The bundle itself may be a link, so the folder it leads to is checked too.
            var bundleDirectory = Path.GetDirectoryName(ContentPaths.ResolveRealPath(Path.GetFullPath(outputPath)))!;
            source = Overlapped(outputDirectory, authoringRoot, modulesDirectory)
                ?? Overlapped(bundleDirectory, authoringRoot, modulesDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failed(
                effective,
                new Diagnostic(
                    "cli.output.invalid",
                    DiagnosticSeverity.Error,
                    $"The output folder '{outputDirectory}' could not be checked: {exception.Message}",
                    "output"
                )
            );
        }

        if (source is not null)
        {
            return Failed(
                effective,
                new Diagnostic(
                    "cli.output.overlaps",
                    DiagnosticSeverity.Error,
                    $"The output folder '{outputDirectory}' overlaps the source folder '{source}'. "
                        + "Build into a folder of its own.",
                    "output"
                )
            );
        }

        // A project may keep its built modules inside itself; its module definitions then sit in definitions/.
        var ownModules = Path.Combine(authoringRoot, ModuleFolder.Name);
        var assemblies = modulesDirectory
            ?? (Directory.Exists(ownModules) && Directory.GetFiles(ownModules, "*.dll").Length > 0 ? ownModules : null);
        if (!TryLoadModules(assemblies, out var effects, out var types, out var broken))
        {
            return Failed(effective, broken);
        }

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                authoringRoot,
                assetRoot,
                effective,
                ContentSchemaVersion.Current,
                Strict: true,
                OutputPath: outputPath,
                Effects: effects,
                Overlays: modulesDirectory is null ? null : [modulesDirectory],
                ModuleDefinitionTypes: types
            )
        );

        if (result.Success)
        {
            try
            {
                File.WriteAllText(
                    Path.Combine(outputDirectory, "interface-bindings.json"),
                    InterfaceBindingNames.ToJson()
                );
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Failed(
                    effective,
                    new Diagnostic(
                        "cli.export.failed",
                        DiagnosticSeverity.Error,
                        $"The interface binding list could not be written: {exception.Message}",
                        "output"
                    )
                );
            }
        }

        Diagnostic[] trust = assemblies is null
            ? []
            :
            [
                new Diagnostic(
                    "cli.modules.full_trust",
                    DiagnosticSeverity.Warning,
                    $"The module assemblies in '{assemblies}' run with full trust, here and in the server and client "
                        + "(ADR-074). Only use modules whose source you trust.",
                    "modules"
                ),
            ];
        if (result.Success && assemblies is not null && CopyModules(assemblies, outputDirectory) is { } copied)
        {
            return new ContentBuildOutcome(
                copied.Severity != DiagnosticSeverity.Error,
                copied.Severity != DiagnosticSeverity.Error ? 0 : 1,
                effective,
                result.BundleHash,
                result.BundlePath,
                [.. result.Diagnostics, .. trust, copied]
            );
        }

        return new ContentBuildOutcome(
            result.Success,
            result.Success ? 0 : 1,
            effective,
            result.BundleHash,
            result.BundlePath,
            [.. result.Diagnostics, .. trust]
        );
    }
#pragma warning restore CA1822

    private static ContentBuildOutcome Failed(ContentRevision revision, Diagnostic diagnostic) =>
        new(false, 1, revision, ContentHash.Empty, null, [diagnostic]);

    /// <summary>
    /// Loads what the modules in a folder add to content: effect kinds and definition types; the engine's when
    /// there is none.
    /// </summary>
    private static bool TryLoadModules(
        string? modulesDirectory,
        out ContentVocabulary effects,
        out IReadOnlyList<Type> definitionTypes,
        out Diagnostic failure
    )
    {
        effects = ContentVocabulary.BuiltIn;
        definitionTypes = [];
        failure = default;
        if (modulesDirectory is null)
        {
            return true;
        }

        try
        {
            var model = ModuleFolder.LoadSharedFrom(modulesDirectory, new RpgShared());
            effects = model?.Effects ?? ContentVocabulary.BuiltIn;
            definitionTypes = model?.Definitions.Types ?? [];
            return true;
        }
        catch (ModuleException exception)
        {
            failure = new Diagnostic("cli.modules.invalid", DiagnosticSeverity.Error, exception.Message, "modules");
            return false;
        }
    }

    /// <summary>The file in a game folder that lists what <c>build</c> copied into it.</summary>
    private const string CopiedListName = ".crybits-build";

    /// <summary>The folders of an authoring root or a module folder that hold source files.</summary>
    private static readonly string[] SourceFolders =
    [
        "definitions",
        "maps",
        "localization",
        "ui",
        "assets",
        ModuleFolder.Name,
    ];

    /// <summary>
    /// Returns the source folder the output folder would write into: the output is that folder, holds it,
    /// or lies inside one of its source folders.
    /// </summary>
    /// <remarks>
    /// One folder has many names (links, letter case, Unicode forms, macOS firmlinks), so paths are not
    /// compared: a file written into one folder is looked for along the other folder's path.
    /// </remarks>
    private static string? Overlapped(string output, string authoringRoot, string? modulesDirectory)
    {
        // The output has to exist to be recognized. What is created for that is removed again.
        var missing = new List<string>();
        for (
            var folder = output;
            folder is not null && !Directory.Exists(folder);
            folder = Path.GetDirectoryName(folder)
        )
        {
            missing.Add(folder);
        }

        Directory.CreateDirectory(output);
        try
        {
            foreach (var source in new[] { authoringRoot, modulesDirectory })
            {
                if (string.IsNullOrWhiteSpace(source) || !Directory.Exists(source))
                {
                    continue;
                }

                if (
                    Holds(output, source)
                    || SourceFolders
                        .Select(folder => Path.Combine(source, folder))
                        .Where(Directory.Exists)
                        .Any(folder => Holds(output, folder) || Holds(folder, output))
                )
                {
                    return Path.GetFullPath(source);
                }
            }

            return null;
        }
        finally
        {
            foreach (var folder in missing)
            {
                Directory.Delete(folder);
            }
        }
    }

    /// <summary>Whether <paramref name="path"/> is the folder or lies inside it, under any name.</summary>
    private static bool Holds(string folder, string path)
    {
        var probe = ".crybits-probe-" + Path.GetRandomFileName();
        var written = Path.Combine(folder, probe);
        File.WriteAllBytes(written, []);
        try
        {
            for (
                var above = ContentPaths.ResolveRealPath(path);
                above is not null;
                above = Path.GetDirectoryName(above)
            )
            {
                if (File.Exists(Path.Combine(above, probe)))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            File.Delete(written);
        }
    }

    private static bool IsWithin(string path, string folder)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(folder), Path.GetFullPath(path));
        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>
    /// Copies module DLLs into a game folder. Only files an earlier build copied are replaced
    /// or removed; anything else in the game folder stays.
    /// </summary>
    /// <param name="modulesDirectory">The folder holding the module DLLs.</param>
    /// <param name="outputDirectory">The game folder that receives <c>modules</c>.</param>
    /// <returns>An error when the copy failed, a warning about module files kept, or <see langword="null"/>.</returns>
    private static Diagnostic? CopyModules(string modulesDirectory, string outputDirectory)
    {
        try
        {
            // Game folder path (with '/') to source file.
            var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(modulesDirectory, "*.dll"))
            {
                files.Add($"{ModuleFolder.Name}/{Path.GetFileName(file)}", file);
            }

            outputDirectory = ContentPaths.ResolveRealPath(outputDirectory);

            var list = Path.Combine(outputDirectory, CopiedListName);
            if (!IsUnlinked(outputDirectory, CopiedListName))
            {
                return Conflict(list, "is a link");
            }

            var copiedBefore = File.Exists(list)
                ? File.ReadAllLines(list)
                    .Where(line =>
                        (
                            line.StartsWith("definitions/", StringComparison.Ordinal)
                            || line.StartsWith(ModuleFolder.Name + "/", StringComparison.Ordinal)
                        )
                        && !line.Contains('\\', StringComparison.Ordinal)
                        && !line.Contains(':', StringComparison.Ordinal)
                        && !line.Split('/').Contains("..")
                        && IsUnlinked(outputDirectory, line)
                    )
                    .ToHashSet(StringComparer.Ordinal)
                : [];

            // A module renamed only in case (or Unicode form) is the same file under a new name.
            var renamed = copiedBefore
                .Where(old => !files.ContainsKey(old))
                .SelectMany(old =>
                    files
                        .Keys.Where(name => IsRespelling(outputDirectory, old, name))
                        .Select(name => (Old: old, New: name))
                )
                .ToList();

            // Check every target before changing anything. A target that already holds the source's bytes
            // is left alone, which also covers a target that is the source file.
            var changed = new List<string>();
            var written = new List<string>();
            foreach (var (name, source) in files)
            {
                var target = Path.Combine(outputDirectory, name);
                if (!IsUnlinked(outputDirectory, name))
                {
                    return Conflict(target, "is a link or lies behind one");
                }

                var exists = File.Exists(target);
                var same = exists && File.ReadAllBytes(target).AsSpan().SequenceEqual(File.ReadAllBytes(source));
                var owned = copiedBefore.Contains(name) || renamed.Exists(pair => pair.New == name);
                if (exists && !same && !owned)
                {
                    return Conflict(target, "exists and was not written by an earlier build");
                }

                if (!same)
                {
                    changed.Add(name);
                }

                // Only what a build created is ever listed, so no other file is removed later.
                if (!exists || owned)
                {
                    written.Add(name);
                }
            }

            Directory.CreateDirectory(outputDirectory);
            foreach (var name in changed)
            {
                var target = Path.Combine(outputDirectory, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(files[name], target, overwrite: true);
            }

            foreach (
                var name in copiedBefore.Where(name =>
                    !files.ContainsKey(name) && !renamed.Exists(pair => pair.Old == name)
                )
            )
            {
                var target = Path.Combine(outputDirectory, name);
                if (File.Exists(target))
                {
                    File.Delete(target);
                    RemoveEmptyFolders(Path.GetDirectoryName(target)!, outputDirectory);
                }
            }

            File.WriteAllLines(list, written);

            var modules = Path.Combine(outputDirectory, ModuleFolder.Name);
            var kept = Directory.Exists(modules)
                ? Directory
                    .GetFiles(modules, "*.dll")
                    .Select(Path.GetFileName)
                    .Where(name =>
                        !files.ContainsKey($"{ModuleFolder.Name}/{name}")
                        && !files.Keys.Any(copied =>
                            IsRespelling(outputDirectory, $"{ModuleFolder.Name}/{name}", copied)
                        )
                    )
                    .Order(StringComparer.Ordinal)
                    .ToArray()
                : [];
            return kept.Length == 0
                ? null
                : new Diagnostic(
                    "cli.modules.kept",
                    DiagnosticSeverity.Warning,
                    $"'{modules}' also holds {string.Join(", ", kept)}, which this build did not copy. "
                        + "The server and client load them.",
                    "modules"
                );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new Diagnostic(
                "cli.modules.copy_failed",
                DiagnosticSeverity.Error,
                $"The modules folder '{modulesDirectory}' could not be copied: {exception.Message}",
                "modules"
            );
        }
    }

    private static Diagnostic Conflict(string target, string reason) =>
        new(
            "cli.modules.output_conflict",
            DiagnosticSeverity.Error,
            $"'{target}' {reason}. Delete it, or build into another folder.",
            "modules"
        );

    /// <summary>Whether no link stands between a resolved folder and a file below it, the file included.</summary>
    private static bool IsUnlinked(string realFolder, string name)
    {
        var path = Path.GetFullPath(Path.Combine(realFolder, name));
        return IsWithin(path, realFolder)
            && string.Equals(ContentPaths.ResolveRealPath(path), path, StringComparison.Ordinal);
    }

    /// <summary>Whether two different names in the output folder lead to one file.</summary>
    private static bool IsRespelling(string output, string first, string second) =>
        string.Equals(first.Normalize(), second.Normalize(), StringComparison.OrdinalIgnoreCase)
        && File.Exists(Path.Combine(output, first))
        && File.Exists(Path.Combine(output, second))
        && !(IsSpelled(output, first) && IsSpelled(output, second));

    // A file system that folds names finds a file under either spelling, but lists only one.
    private static bool IsSpelled(string folder, string name)
    {
        foreach (var segment in name.Split('/'))
        {
            if (
                !Directory
                    .EnumerateFileSystemEntries(folder)
                    .Any(entry => string.Equals(Path.GetFileName(entry), segment, StringComparison.Ordinal))
            )
            {
                return false;
            }

            folder = Path.Combine(folder, segment);
        }

        return true;
    }

    private static void RemoveEmptyFolders(string folder, string stopAt)
    {
        while (!IsWithin(stopAt, folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
            folder = Path.GetDirectoryName(folder)!;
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
