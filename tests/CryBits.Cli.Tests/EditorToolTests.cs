using System.Diagnostics;
using CryBits.Cli.Mcp;

namespace CryBits.Cli.Tests;

/// <summary>The editor MCP tools drive the real headless editor and work for two agents at once.</summary>
public sealed class EditorToolTests
{
    [Fact]
    public async Task An_agent_opens_the_sample_changes_an_item_price_saves_and_sees_the_git_change()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string folder = CopySample();
        var tools = new EditorTools(new Repository(Root()));
        try
        {
            Run("git", folder, "init");
            Run("git", folder, "add", "-A");

            await tools.OpenProject(folder, ct);
            await tools.Click("Definitions", ct);
            await tools.Click("Items", ct);
            await tools.Click("Health potion", ct);
            await tools.Type("42", "Price", commit: true, cancellationToken: ct);
            string saved = await tools.Click("Save", ct);
            Assert.Contains("Saved.", saved, StringComparison.Ordinal);

            string file = Path.Combine(folder, "definitions", "items-consumables.json");
            Assert.Contains("\"price\": 42", File.ReadAllText(file), StringComparison.Ordinal);
            string diff = Run("git", folder, "diff", "--name-only");
            Assert.Contains("items-consumables.json", diff, StringComparison.Ordinal);
            IEnumerable<ModelContextProtocol.Protocol.ContentBlock> picture = await tools.Picture(ct);
            Assert.Equal(2, picture.Count());
        }
        finally
        {
            await tools.Close(ct);
            Delete(folder);
        }
    }

    [Fact]
    public async Task Two_agents_can_edit_two_projects_at_the_same_time()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string first = CopySample();
        string second = CopySample();
        var one = new EditorTools(new Repository(Root()));
        var two = new EditorTools(new Repository(Root()));
        try
        {
            await Task.WhenAll(one.OpenProject(first, ct), two.OpenProject(second, ct));
            await Task.WhenAll(
                one.Click("Definitions", ct),
                two.Click("Definitions", ct));
            await Task.WhenAll(
                one.Click("Items", ct),
                two.Click("Items", ct));
            await Task.WhenAll(
                one.Click("Health potion", ct),
                two.Click("Health potion", ct));
            await Task.WhenAll(
                one.Type("42", "Price", commit: true, cancellationToken: ct),
                two.Type("43", "Price", commit: true, cancellationToken: ct));
            await Task.WhenAll(
                one.Click("Save", ct),
                two.Click("Save", ct));

            Assert.Contains(
                "\"price\": 42",
                File.ReadAllText(Path.Combine(first, "definitions", "items-consumables.json")),
                StringComparison.Ordinal);
            Assert.Contains(
                "\"price\": 43",
                File.ReadAllText(Path.Combine(second, "definitions", "items-consumables.json")),
                StringComparison.Ordinal);
        }
        finally
        {
            await one.Close(ct);
            await two.Close(ct);
            Delete(first);
            Delete(second);
        }
    }

    private static string Root()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "CryBits.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("The CryBits checkout was not found above the test output.");
    }

    private static string CopySample()
    {
        string source = Path.Combine(Root(), "samples", "StarterGame");
        string target = Directory.CreateTempSubdirectory("crybits-editor-tool-").FullName;
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            if (Path.GetFileName(file).StartsWith(".crybits-probe-", StringComparison.Ordinal)
                || relative.Equals("modules", StringComparison.Ordinal)
                || relative.StartsWith("modules" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            string copy = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        return target;
    }

    private static string Run(string program, string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{program} {string.Join(' ', arguments)} failed: {error}");
        }

        return output;
    }

    private static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
