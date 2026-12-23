namespace CryBits.Editor.Tests;

/// <summary>A throwaway copy of <c>samples/StarterGame</c>.</summary>
internal static class StarterGameCopy
{
    public static string Create()
    {
        var source = Source();
        var target = Directory.CreateTempSubdirectory("crybits-starter-").FullName;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (relative.Equals("modules", StringComparison.Ordinal)
                || relative.StartsWith("modules" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            var copy = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        return target;
    }

    private static string Source()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "samples", "StarterGame");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("samples/StarterGame was not found above the test output.");
    }
}
