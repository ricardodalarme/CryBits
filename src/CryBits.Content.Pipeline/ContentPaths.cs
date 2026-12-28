namespace CryBits.Content.Pipeline;

/// <summary>Resolves tool-supplied relative paths without leaving the project folder.</summary>
/// <remarks>
/// A tool path is checked twice: lexically after normalization (rejecting absolute paths, <c>..</c>
/// segments, and controls) and again after resolving every existing symbolic link. A link inside the
/// project that points outside is refused even though its lexical path looks local.
/// </remarks>
public static class ContentPaths
{
    private const int MaxLinkHops = 40;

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

        if (
            Path.IsPathRooted(relativePath)
            || relativePath.StartsWith('/', StringComparison.Ordinal)
            || relativePath.StartsWith('\\', StringComparison.Ordinal)
            || (relativePath.Length >= 2 && relativePath[1] == ':')
        )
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
        catch (Exception exception)
            when (exception is ArgumentException or NotSupportedException or PathTooLongException)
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
                FormattableString.Invariant(
                    $"The path '{relativePath}' cannot be resolved safely: {exception.Message}"
                ),
                exception
            );
        }

        if (!IsWithin(realRoot, realFull))
        {
            throw Outside(relativePath, "a symbolic link points outside the project folder");
        }

        return full;
    }

    /// <summary>Refuses a project folder that holds a symbolic link leading outside of it.</summary>
    /// <remarks>
    /// Loading a project reads its whole tree, so every link is checked first. Linked folders are not
    /// entered: a link that stays inside leads to entries this walk already visits.
    /// </remarks>
    /// <param name="projectRoot">The project folder root.</param>
    /// <exception cref="ContentToolException">A link leads outside the folder or cannot be resolved.</exception>
    public static void RequireLinksInside(string projectRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        var root = Path.GetFullPath(projectRoot);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));
        while (pending.TryPop(out var directory))
        {
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                if (entry.LinkTarget is not null)
                {
                    ResolveInsideProject(root, Path.GetRelativePath(root, entry.FullName));
                }
                else if (entry is DirectoryInfo child)
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static ContentToolException Outside(string relativePath, string reason) =>
        new(
            "content.path.outside-project",
            FormattableString.Invariant($"The path '{relativePath}' is refused: {reason}.")
        );

    // Always case-sensitive: folding case would accept a sibling folder on a case-sensitive volume.
    private static bool IsWithin(string root, string path)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(root);
        return string.Equals(path, fullRoot, StringComparison.Ordinal)
            || path.StartsWith(
                Path.EndsInDirectorySeparator(fullRoot) ? fullRoot : fullRoot + Path.DirectorySeparatorChar,
                StringComparison.Ordinal
            );
    }

    /// <summary>Resolves every symbolic link along a path the way the file system follows them.</summary>
    /// <remarks>
    /// A link target is walked one segment at a time, so <c>..</c> applies to the folder a preceding
    /// link leads to and not to the text of the target.
    /// </remarks>
    /// <param name="path">The path to resolve.</param>
    /// <returns>The path without symbolic link components.</returns>
    /// <exception cref="IOException">The path follows too many links.</exception>
    public static string ResolveRealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full) ?? string.Empty;
        var pending = new Stack<string>();
        Push(pending, full[current.Length..]);
        var hops = 0;
        while (pending.TryPop(out var segment))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }

            var next = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            if (info.LinkTarget is not { } target)
            {
                current = next;
                continue;
            }

            if (++hops > MaxLinkHops)
            {
                throw new IOException(FormattableString.Invariant($"'{path}' follows too many symbolic links."));
            }

            if (Path.IsPathRooted(target))
            {
                var targetRoot = Path.GetPathRoot(target)!;
                current = Path.IsPathFullyQualified(target) ? targetRoot : Path.GetPathRoot(current)!;
                target = target[targetRoot.Length..];
            }

            Push(pending, target);
        }

        return current;
    }

    private static void Push(Stack<string> pending, string path)
    {
        var segments = path.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries
        );
        for (var index = segments.Length - 1; index >= 0; index--)
        {
            pending.Push(segments[index]);
        }
    }
}
