using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Reading;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;

namespace CryBits.Server.Content;

/// <summary>Loads the game a server runs from the output folder of the content build.</summary>
public static class GameContent
{
    /// <summary>The bundle name the server prefers when a folder holds several.</summary>
    public const string BundleName = "content.cbz";

    /// <summary>Reads, decodes and validates the bundle at a path.</summary>
    /// <param name="path">A bundle file, or a folder that holds one <c>*.cbz</c> bundle.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects, or <see langword="null"/> for
    /// <see cref="ContentVocabulary.BuiltIn"/>.
    /// </param>
    /// <returns>The validated snapshot.</returns>
    /// <exception cref="InvalidOperationException">The bundle is missing or broken; the message names it.</exception>
    public static ContentSnapshot Load(string path, ContentVocabulary? effects = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var registry = effects ?? ContentVocabulary.BuiltIn;

        var file = Locate(Path.GetFullPath(path));
        var schema = ContentSchemaIdentity.Compute(ContentSchemaVersion.Current);
        var decoded = ContentBundleSnapshotReader.Read(File.ReadAllBytes(file), schema, effects: registry);
        if (!decoded.Success || decoded.Snapshot is null)
        {
            var error = decoded.Error!.Value;
            throw new InvalidOperationException($"The game bundle '{file}' cannot be read: {error.Message}");
        }

        var report = ContentValidator.Validate(decoded.Snapshot, registry);
        if (report.HasErrors)
        {
            var codes = string.Join(
                ", ",
                report
                    .Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .Take(5)
                    .Select(static diagnostic => $"{diagnostic.Code} {diagnostic.Message}")
            );
            throw new InvalidOperationException($"The game bundle '{file}' is invalid: {codes}");
        }

        return decoded.Snapshot;
    }

    private static string Locate(string path)
    {
        if (File.Exists(path))
        {
            return path;
        }

        if (!Directory.Exists(path))
        {
            throw new InvalidOperationException($"The game folder '{path}' does not exist.");
        }

        var preferred = Path.Combine(path, BundleName);
        if (File.Exists(preferred))
        {
            return preferred;
        }

        var bundles = Directory.GetFiles(path, "*.cbz");
        return bundles.Length == 1
            ? bundles[0]
            : throw new InvalidOperationException(
                $"The game folder '{path}' must hold {BundleName} (found {bundles.Length} bundles). "
                    + $"Build it with: dotnet run --project src/CryBits.Cli -- build <game source> --output {preferred}"
            );
    }
}
