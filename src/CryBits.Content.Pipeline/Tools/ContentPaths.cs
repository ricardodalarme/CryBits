namespace CryBits.Content.Pipeline.Tools;

/// <summary>Resolves tool-supplied relative paths without leaving the project folder.</summary>
/// <remarks>
/// A tool path is checked twice: lexically after normalization (rejecting absolute paths, <c>..</c>
/// segments, and controls) and again after resolving every existing symbolic link. A link inside the
/// project that points outside is refused even though its lexical path looks local.
/// </remarks>
public static class ContentPaths
{
    /// <summary>Resolves one project-relative path and refuses escapes.</summary>
    /// <param name="projectRoot">The absolute project folder root.</param>
    /// <param name="relativePath">The relative path supplied by the tool caller.</param>
    /// <returns>The absolute path inside the project folder.</returns>
    /// <exception cref="ContentToolException">
    /// The path is empty, rooted, traverses upward, contains a control character, or resolves through a
    /// symbolic link to a location outside the project folder.
    /// </exception>
    public static string ResolveInsideProject(string projectRoot, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new ContentToolException("content.path.empty", "A project-relative path is required.");
        }

        foreach (var character in relativePath)
        {
            if (char.IsControl(character))
            {
                throw Outside(relativePath, "it contains a control character");
            }
        }

        if (Path.IsPathRooted(relativePath) ||
            relativePath.StartsWith('/') ||
            relativePath.StartsWith('\\') ||
            (relativePath.Length >= 2 && relativePath[1] == ':'))
        {
            throw Outside(relativePath, "an absolute path is not allowed");
        }

        foreach (var segment in relativePath.Split('/', '\\'))
        {
            if (segment == "..")
            {
                throw Outside(relativePath, "the path traverses above the project folder");
            }

            if (segment.Contains(':', StringComparison.Ordinal))
            {
                throw Outside(relativePath, "the path contains a drive or stream separator");
            }
        }

        var root = Path.GetFullPath(projectRoot);

        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(root, relativePath));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw Outside(relativePath, "the path is not valid on this computer");
        }

        if (!IsWithin(root, full))
        {
            throw Outside(relativePath, "the path leaves the project folder");
        }

        string realRoot;
        string realFull;
        try
        {
            realRoot = ResolveRealPath(root);
            realFull = ResolveRealPath(full);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ContentToolException(
                "content.path.resolve-failed",
                FormattableString.Invariant($"The path '{relativePath}' cannot be resolved safely: {exception.Message}"),
                exception);
        }

        if (!IsWithin(realRoot, realFull))
        {
            throw Outside(relativePath, "a symbolic link points outside the project folder");
        }

        return full;
    }

    private static ContentToolException Outside(string relativePath, string reason) =>
        new(
            "content.path.outside-project",
            FormattableString.Invariant($"The path '{relativePath}' is refused: {reason}."));

    private static bool IsWithin(string root, string path)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var fullPath = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (string.Equals(fullPath, fullRoot, comparison))
        {
            return true;
        }

        return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison);
    }

    /// <summary>Resolves every symbolic link along a path, keeping the final absolute path.</summary>
    /// <param name="path">The path to resolve.</param>
    /// <returns>The path with symbolic link components resolved.</returns>
    public static string ResolveRealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var current = root;
        var remainder = full[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in remainder)
        {
            var next = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(next)
                ? new DirectoryInfo(next)
                : new FileInfo(next);
            if (info.LinkTarget is not null)
            {
                var target = info.ResolveLinkTarget(returnFinalTarget: true);
                if (target is not null)
                {
                    next = ResolveRealPath(target.FullName);
                }
            }

            current = next;
        }

        return Path.GetFullPath(current);
    }
}
