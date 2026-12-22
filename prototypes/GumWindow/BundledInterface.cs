using ToolsUtilities;

/// <summary>Serves a Gum project from memory, the way a content bundle would.</summary>
internal static class BundledInterface
{
    /// <summary>Reads every file once, then answers Gum from memory under a folder that does not exist.</summary>
    public static (string ProjectPath, Func<int> Reads) Mount(string sourceFolder, string projectFile)
    {
        var files = Directory
            .EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories)
            .ToDictionary(
                file => Path.GetRelativePath(sourceFolder, file).Replace('\\', '/'),
                File.ReadAllBytes,
                StringComparer.OrdinalIgnoreCase);

        string root = Path.Combine(Path.GetTempPath(), "crybits-bundle-" + Path.GetRandomFileName());
        string prefix = root.Replace('\\', '/') + "/";
        int reads = 0;
        FileManager.CustomGetStreamFromFile = path =>
        {
            string full = path.Replace('\\', '/');
            string key = full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full[prefix.Length..] : full;
            if (!files.TryGetValue(key, out byte[]? bytes))
                throw new FileNotFoundException($"Not in the bundle: {key}");
            reads++;
            return new MemoryStream(bytes, writable: false);
        };
        return (Path.Combine(root, projectFile), () => reads);
    }
}
