using System.Text.Json;

namespace CryBits.Content.Cli.Services;

/// <summary>
/// Reads the asset manifest of an authoring workspace so a publish can upload its source assets.
/// </summary>
/// <remarks>
/// The manifest is the only place an authoring path is declared. Uploading those files before a bundle
/// publish lets a later workspace open against that revision re-materialize textures and fonts instead
/// of failing on a missing source asset. Paths are confined to the asset root.
/// </remarks>
public static class ContentAssetManifest
{
    /// <summary>Reads the source paths declared by <c>assets.json</c>.</summary>
    /// <param name="authoringRoot">The authoring root.</param>
    /// <returns>The relative paths in declaration order; an empty list when the manifest is absent.</returns>
    /// <exception cref="JsonException">The manifest is not valid JSON.</exception>
    public static IReadOnlyList<string> ReadPaths(string authoringRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authoringRoot);

        var path = Path.Combine(authoringRoot, "assets.json");
        if (!File.Exists(path))
        {
            return [];
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("assets", out var assets) ||
            assets.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var paths = new List<string>();
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind == JsonValueKind.Object &&
                asset.TryGetProperty("path", out var value) &&
                value.ValueKind == JsonValueKind.String)
            {
                var relative = value.GetString();
                if (!string.IsNullOrWhiteSpace(relative))
                {
                    paths.Add(relative);
                }
            }
        }

        return paths;
    }

    /// <summary>Resolves one manifest path inside the asset root.</summary>
    /// <param name="assetRoot">The asset root.</param>
    /// <param name="relativePath">The manifest-relative path.</param>
    /// <returns>The absolute path.</returns>
    /// <exception cref="InvalidOperationException">The path escapes the asset root or does not exist.</exception>
    public static string Resolve(string assetRoot, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        if (Path.IsPathRooted(relativePath))
        {
            throw new InvalidOperationException("The asset manifest path must be relative.");
        }

        var root = Path.GetFullPath(assetRoot);
        var full = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!full.StartsWith(prefix, comparison))
        {
            throw new InvalidOperationException("The asset manifest path escapes the asset root.");
        }

        if (!File.Exists(full))
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The source asset '{relativePath}' does not exist."));
        }

        return full;
    }
}
