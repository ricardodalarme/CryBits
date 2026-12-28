using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace CryBits.Cli.Tests;

/// <summary>Shared MCP client and StarterGame copy helpers for content tool tests.</summary>
internal static class ContentTestClient
{
    public static async Task<McpClient> ConnectAsync(CancellationToken ct)
    {
        var root = FindRoot();
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = [Path.Combine(AppContext.BaseDirectory, "crybits.dll"), "mcp"],
                WorkingDirectory = root,
            }
        );
        return await McpClient.CreateAsync(transport, cancellationToken: ct);
    }

    public static async Task<string> CallAsync(
        McpClient client,
        string tool,
        Dictionary<string, object?> arguments,
        CancellationToken ct
    )
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static block => block.Text));
        Assert.False(result.IsError ?? false, $"{tool} failed: {text}");
        return text;
    }

    public static async Task<string> CallErrorAsync(
        McpClient client,
        string tool,
        Dictionary<string, object?> arguments,
        CancellationToken ct
    )
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static block => block.Text));
        Assert.True(result.IsError ?? false, $"{tool} unexpectedly succeeded: {text}");
        return text;
    }

    public static string FirstLineId(string text, string prefix)
    {
        var line = text.Split('\n')[0];
        Assert.StartsWith(prefix, line, StringComparison.Ordinal);
        return line[prefix.Length..].Trim();
    }

    public static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (IOException) { }
    }

    public static string BuiltAssembly(string project, string fileName)
    {
        var folder = Path.Combine(FindRoot(), "artifacts", "bin", project);
        if (!Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"The build output folder '{folder}' was not found.");
        }

        return Directory
            .EnumerateFiles(folder, fileName, SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault()
            ?? throw new FileNotFoundException($"The built assembly '{fileName}' was not found under '{folder}'.");
    }

    public static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "CryBits.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("The CryBits checkout root was not found above the test output.");
    }

    public static class StarterCopy
    {
        public static string Create()
        {
            var source = Path.Combine(FindRoot(), "samples", "StarterGame");
            var target = Directory.CreateTempSubdirectory("crybits-mcp-starter-").FullName;
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, file);
                if (
                    Path.GetFileName(file).StartsWith(".crybits-probe-", StringComparison.Ordinal)
                    || relative.Equals("modules", StringComparison.Ordinal)
                    || relative.StartsWith("modules" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || relative.StartsWith("tools" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                )
                {
                    continue;
                }

                var copy = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                try
                {
                    File.Copy(file, copy);
                }
                catch (FileNotFoundException)
                {
                    // Another test's content build probes folder identity with a short-lived marker file.
                }
            }

            return target;
        }
    }
}
