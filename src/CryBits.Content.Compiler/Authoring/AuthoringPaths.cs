
namespace CryBits.Content.Compiler.Authoring;

/// <summary>
/// Root-relative path helpers shared by the authoring loader and the asset pipeline.
/// </summary>
/// <remarks>
/// Every path crossing a diagnostic, a manifest, or the bundle is normalized to forward slashes and
/// compared ordinally. The compiler never embeds an absolute path in content.
/// </remarks>
internal static class AuthoringPaths
{
    /// <summary>Returns a root-relative path with forward slashes.</summary>
    /// <param name="root">The root directory.</param>
    /// <param name="path">The absolute or relative path.</param>
    /// <returns>The normalized relative path.</returns>
    internal static string Relative(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>Combines a root with a forward-slash relative path.</summary>
    /// <param name="root">The root directory.</param>
    /// <param name="relativePath">The relative path.</param>
    /// <returns>The platform path.</returns>
    internal static string Combine(string root, string relativePath) =>
        Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Returns the ordinal-sorted JSON files directly inside a directory.</summary>
    /// <param name="root">The authoring root.</param>
    /// <param name="directory">The root-relative directory.</param>
    /// <returns>The absolute paths in deterministic order.</returns>
    internal static string[] JsonFiles(string root, string directory)
    {
        var path = Combine(root, directory);
        if (!Directory.Exists(path))
        {
            return [];
        }

        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(path))
        {
            if (string.Equals(Path.GetExtension(file), ".json", StringComparison.Ordinal))
            {
                files.Add(file);
            }
        }

        files.Sort(static (left, right) => string.CompareOrdinal(left, right));
        return [.. files];
    }
}
