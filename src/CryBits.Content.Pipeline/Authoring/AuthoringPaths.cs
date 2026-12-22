using CryBits.Content.Pipeline.Diagnostics;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Root-relative path helpers shared by the authoring loader and the asset pipeline.
/// </summary>
/// <remarks>
/// <para>
/// Every path crossing a diagnostic, a manifest, or the bundle is normalized to forward slashes and
/// compared ordinally. The compiler never embeds an absolute path in content.
/// </para>
/// <para>
/// Asset paths are confined to the asset root: an absolute path, a rooted path, or a <c>..</c>
/// segment that resolves outside the root is rejected before any file is opened.
/// </para>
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

    /// <summary>Resolves an authored relative path inside a root.</summary>
    /// <param name="root">The root directory.</param>
    /// <param name="relativePath">The authored relative path.</param>
    /// <param name="resolved">The absolute path when the path is confined.</param>
    /// <param name="error">The invariant failure description when the path is rejected.</param>
    /// <returns><see langword="true"/> when the path stays inside the root.</returns>
    internal static bool TryResolve(
        string root,
        string relativePath,
        out string resolved,
        out string? error)
    {
        resolved = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            error = "The asset path must be a relative path inside the asset root.";
            return false;
        }

        string fullRoot;
        string fullPath;
        try
        {
            fullRoot = Path.GetFullPath(root);
            fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            error = "The asset path is not a valid file path.";
            return false;
        }

        var separator = Path.DirectorySeparatorChar;
        var prefix = fullRoot.EndsWith(separator)
            ? fullRoot
            : fullRoot + separator;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!fullPath.StartsWith(prefix, comparison))
        {
            error = "The asset path escapes the asset root.";
            return false;
        }

        resolved = fullPath;
        return true;
    }

    /// <summary>Returns the ordinal-sorted JSON files directly inside a directory.</summary>
    /// <param name="root">The authoring root.</param>
    /// <param name="directory">The root-relative directory.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The absolute paths in deterministic order.</returns>
    internal static string[] JsonFiles(
        string root,
        string directory,
        CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        var path = Combine(root, directory);
        try
        {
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
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.ReadFailed,
                "The authoring directory cannot be enumerated.",
                CompileSources.Document(directory),
                "Check the directory permissions and recompile.");
            return [];
        }
    }
}
