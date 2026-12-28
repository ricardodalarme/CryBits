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
            if (
                relative.Equals("modules", StringComparison.Ordinal)
                || relative.StartsWith("modules" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || Path.GetFileName(file).StartsWith(".crybits-probe-", StringComparison.Ordinal)
            )
            {
                continue;
            }

            var copy = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        return target;
    }

    /// <summary>A throwaway copy of the starter game with the sample mining module's shared DLL and ore definitions.</summary>
    public static string CreateWithMiningModule()
    {
        var target = Create();
        var modules = Directory.CreateDirectory(Path.Combine(target, "modules")).FullName;
        File.Copy(
            Path.Combine(AppContext.BaseDirectory, "Mining.Shared.dll"),
            Path.Combine(modules, "Mining.Shared.dll")
        );
        var source = Path.Combine(Source(), "modules", "MiningModule", "content", "definitions", "mygame.ore");
        var definitions = Directory.CreateDirectory(Path.Combine(target, "definitions", "mygame.ore")).FullName;
        foreach (var file in Directory.GetFiles(source, "*.json"))
        {
            File.Copy(file, Path.Combine(definitions, Path.GetFileName(file)));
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
