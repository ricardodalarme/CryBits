using System.Diagnostics;
using System.Text.Json.Nodes;
using CryBits.Cli.Mcp;
using CryBits.Cli.Mcp.Editor;

namespace CryBits.Cli.Tests.Mcp.Editor;

/// <summary>The editor MCP tools drive the real headless editor and work for two agents at once.</summary>
public sealed class EditorToolTests
{
    [Fact]
    public async Task An_agent_opens_the_sample_changes_an_item_price_saves_and_sees_the_git_change()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = CopySample();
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
            var saved = await tools.Click("Save", ct);
            Assert.Contains("Saved.", saved, StringComparison.Ordinal);

            var file = Path.Combine(folder, "definitions", "items", "consumables.json");
            Assert.Contains("\"price\": 42", File.ReadAllText(file), StringComparison.Ordinal);
            var diff = Run("git", folder, "diff", "--name-only");
            Assert.Contains("definitions/items/consumables.json", diff, StringComparison.Ordinal);
            var picture = await tools.Picture(ct);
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
        var ct = TestContext.Current.CancellationToken;
        var first = CopySample();
        var second = CopySample();
        var one = new EditorTools(new Repository(Root()));
        var two = new EditorTools(new Repository(Root()));
        try
        {
            await Task.WhenAll(one.OpenProject(first, ct), two.OpenProject(second, ct));
            await Task.WhenAll(one.Click("Definitions", ct), two.Click("Definitions", ct));
            await Task.WhenAll(one.Click("Items", ct), two.Click("Items", ct));
            await Task.WhenAll(one.Click("Health potion", ct), two.Click("Health potion", ct));
            await Task.WhenAll(
                one.Type("42", "Price", commit: true, cancellationToken: ct),
                two.Type("43", "Price", commit: true, cancellationToken: ct)
            );
            await Task.WhenAll(one.Click("Save", ct), two.Click("Save", ct));

            Assert.Contains(
                "\"price\": 42",
                File.ReadAllText(Path.Combine(first, "definitions", "items", "consumables.json")),
                StringComparison.Ordinal
            );
            Assert.Contains(
                "\"price\": 43",
                File.ReadAllText(Path.Combine(second, "definitions", "items", "consumables.json")),
                StringComparison.Ordinal
            );
        }
        finally
        {
            await one.Close(ct);
            await two.Close(ct);
            Delete(first);
            Delete(second);
        }
    }

    [Fact]
    public async Task State_survives_separate_tool_instances_as_the_mcp_server_creates_them()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = CopySample();
        var repository = new Repository(Root());
        var registry = new EditorSessionRegistry(repository);
        try
        {
            var opened = await new EditorTools(repository, registry).OpenProject(folder, ct);
            Assert.Contains("state: project=", opened, StringComparison.Ordinal);
            Assert.True(registry.IsRunning());

            var snapshot = await new EditorTools(repository, registry).Snapshot(cancellationToken: ct);
            Assert.Contains("state: project=", snapshot, StringComparison.Ordinal);
            var clicked = await new EditorTools(repository, registry).Click("Definitions", ct);
            Assert.Contains("module=definitions", clicked, StringComparison.Ordinal);
            await new EditorTools(repository, registry).Click("Items", ct);
            await new EditorTools(repository, registry).Click("Health potion", ct);
            await new EditorTools(repository, registry).Type("42", "Price", commit: true, cancellationToken: ct);
            var saved = await new EditorTools(repository, registry).Click("Save", ct);
            Assert.Contains("Saved.", saved, StringComparison.Ordinal);

            var file = Path.Combine(folder, "definitions", "items", "consumables.json");
            Assert.Contains("\"price\": 42", File.ReadAllText(file), StringComparison.Ordinal);

            var tools = new EditorTools(repository, registry);
            await AssertToolError(() => tools.Click("No such control", ct), "not found:");
            await AssertToolError(() => tools.Click("Redo", ct), "disabled:");
            await AssertToolError(() => tools.Click("Play output", ct), "hidden:");

            await new EditorTools(repository, registry).Close(ct);
            Assert.False(registry.IsRunning());
            await AssertToolError(
                () => new EditorTools(repository, registry).Snapshot(cancellationToken: ct),
                "No project is open"
            );
        }
        finally
        {
            await registry.DisposeAsync();
            Delete(folder);
        }
    }

    [Fact]
    public async Task A_question_from_the_editor_is_not_answered_yes_unless_the_agent_confirms()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = CopySample();
        var file = Path.Combine(folder, "definitions", "items", "consumables.json");
        var tools = new EditorTools(new Repository(Root()));
        try
        {
            await tools.OpenProject(folder, ct);
            await tools.Click("Definitions", ct);
            await tools.Click("Items", ct);
            await tools.Click("Health potion", ct);
            await tools.Type("42", "Price", commit: true, cancellationToken: ct);

            await AssertToolError(() => tools.OpenProject(folder, ct), "unsaved changes");

            // Another program rewrites the file the editor is about to save.
            var theirs = File.ReadAllText(file) + "\n";
            File.WriteAllText(file, theirs);
            await AssertToolError(
                () => tools.PressKey("Ctrl+S", cancellationToken: ct),
                "Files changed outside the editor"
            );
            Assert.Equal(theirs, File.ReadAllText(file));

            var saved = await tools.PressKey("Ctrl+S", cancellationToken: ct, confirm: true);
            Assert.Contains("Saved.", saved, StringComparison.Ordinal);
            Assert.Contains("\"price\": 42", File.ReadAllText(file), StringComparison.Ordinal);

            await tools.Type("43", "Price", commit: true, cancellationToken: ct);
            var reopened = await tools.OpenProject(folder, ct, discardChanges: true);
            Assert.Contains("dirty=false", reopened, StringComparison.Ordinal);
        }
        finally
        {
            await tools.Close(ct);
            Delete(folder);
        }
    }

    [Fact]
    public async Task Disposing_an_editor_process_stops_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var process = await EditorConnection.StartAsync(new Repository(Root()), ct);
        Assert.True(process.IsRunning);
        await process.DisposeAsync();
        Assert.False(process.IsRunning);
    }

    [Fact]
    public async Task One_server_keeps_two_sessions_and_routes_calls_by_project()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = CopySample();
        var second = CopySample();
        var repository = new Repository(Root());
        var registry = new EditorSessionRegistry(repository);
        var tools = new EditorTools(repository, registry);
        try
        {
            await Task.WhenAll(tools.OpenProject(first, ct), tools.OpenProject(second, ct));
            Assert.True(registry.IsRunning(first));
            Assert.True(registry.IsRunning(second));

            await Task.WhenAll(tools.Click("Definitions", ct, first), tools.Click("Definitions", ct, second));
            await Task.WhenAll(tools.Click("Items", ct, first), tools.Click("Items", ct, second));
            await Task.WhenAll(tools.Click("Health potion", ct, first), tools.Click("Health potion", ct, second));
            await Task.WhenAll(
                tools.Type("42", "Price", commit: true, cancellationToken: ct, project: first),
                tools.Type("43", "Price", commit: true, cancellationToken: ct, project: second)
            );
            await Task.WhenAll(tools.Click("Save", ct, first), tools.Click("Save", ct, second));

            Assert.Contains(
                "\"price\": 42",
                File.ReadAllText(Path.Combine(first, "definitions", "items", "consumables.json")),
                StringComparison.Ordinal
            );
            Assert.Contains(
                "\"price\": 43",
                File.ReadAllText(Path.Combine(second, "definitions", "items", "consumables.json")),
                StringComparison.Ordinal
            );

            await tools.Close(ct, first);
            Assert.False(registry.IsRunning(first));
            Assert.True(registry.IsRunning(second));
            await tools.Close(ct);
            Assert.False(registry.IsRunning(second));
        }
        finally
        {
            await registry.DisposeAsync();
            Delete(first);
            Delete(second);
        }
    }

    [Fact]
    public async Task A_real_crybits_mcp_pipe_keeps_the_editor_between_calls()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = CopySample();
        Run("git", folder, "init");
        Run("git", folder, "add", "-A");
        await using var server = McpPipe.Start(Root());
        try
        {
            await server.InitializeAsync(ct);
            var opened = await server.CallAsync("editor_open_project", new JsonObject { ["path"] = folder }, ct);
            Assert.Contains("state: project=", opened, StringComparison.Ordinal);
            var snapshot = await server.CallAsync("editor_snapshot", [], ct);
            Assert.Contains("project=" + folder, snapshot, StringComparison.Ordinal);
            var missing = await server.CallAsync(
                "editor_click",
                new JsonObject { ["name"] = "Does not exist" },
                ct,
                expectError: true
            );
            Assert.Contains("not found:", missing, StringComparison.Ordinal);
            var disabled = await server.CallAsync(
                "editor_click",
                new JsonObject { ["name"] = "Undo" },
                ct,
                expectError: true
            );
            Assert.Contains("disabled:", disabled, StringComparison.Ordinal);
            var hidden = await server.CallAsync(
                "editor_click",
                new JsonObject { ["name"] = "Play output" },
                ct,
                expectError: true
            );
            Assert.Contains("hidden:", hidden, StringComparison.Ordinal);

            await server.CallAsync("editor_click", new JsonObject { ["name"] = "Definitions" }, ct);
            await server.CallAsync("editor_click", new JsonObject { ["name"] = "Items" }, ct);
            await server.CallAsync("editor_click", new JsonObject { ["name"] = "Health potion" }, ct);
            await server.CallAsync(
                "editor_type",
                new JsonObject
                {
                    ["text"] = "42",
                    ["name"] = "Price",
                    ["commit"] = true,
                },
                ct
            );
            var saved = await server.CallAsync("editor_click", new JsonObject { ["name"] = "Save" }, ct);
            Assert.Contains("Saved.", saved, StringComparison.Ordinal);

            var file = Path.Combine(folder, "definitions", "items", "consumables.json");
            Assert.Contains("\"price\": 42", File.ReadAllText(file), StringComparison.Ordinal);
            Assert.Contains(
                "definitions/items/consumables.json",
                Run("git", folder, "diff", "--name-only"),
                StringComparison.Ordinal
            );

            await server.CallAsync("editor_close", [], ct);
            var closed = await server.CallAsync("editor_snapshot", [], ct, expectError: true);
            Assert.Contains("No project is open", closed, StringComparison.Ordinal);
        }
        finally
        {
            await server.DisposeAsync();
            Delete(folder);
        }
    }

    private sealed class McpPipe : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly StreamWriter _input;
        private readonly StreamReader _output;
        private readonly Task<string> _errors;
        private int _id;

        private McpPipe(Process process)
        {
            _process = process;
            _input = process.StandardInput;
            _output = process.StandardOutput;
            _errors = process.StandardError.ReadToEndAsync();
        }

        public static McpPipe Start(string root)
        {
            var editorProgram = typeof(EditorTools).Assembly.Location;
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(editorProgram);
            start.ArgumentList.Add("mcp");
            start.Environment["CRYBITS_ROOT"] = root;
            var process = Process.Start(start) ?? throw new InvalidOperationException("crybits mcp did not start.");
            return new McpPipe(process);
        }

        public async Task InitializeAsync(CancellationToken ct)
        {
            var response = await SendAsync(
                    new JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = 1,
                        ["method"] = "initialize",
                        ["params"] = new JsonObject
                        {
                            ["protocolVersion"] = "2025-06-18",
                            ["capabilities"] = new JsonObject(),
                            ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
                        },
                    },
                    1,
                    ct
                )
                .ConfigureAwait(false);
            Assert.NotNull(response["result"]);
            await _input
                .WriteLineAsync( /*lang=json,strict*/
                    "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"
                )
                .ConfigureAwait(false);
            await _input.FlushAsync(ct).ConfigureAwait(false);
        }

        public async Task<string> CallAsync(
            string tool,
            JsonObject arguments,
            CancellationToken ct,
            bool expectError = false
        )
        {
            var id = Interlocked.Increment(ref _id) + 1;
            var response = await SendAsync(
                    new JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = id,
                        ["method"] = "tools/call",
                        ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments },
                    },
                    id,
                    ct
                )
                .ConfigureAwait(false);
            var result = response["result"]?.AsObject()
                ?? throw new InvalidOperationException("No tool result: " + response.ToJsonString());
            var isError = result["isError"]?.GetValue<bool>() == true;
            var text = result["content"]?.AsArray()?.FirstOrDefault()?["text"]?.GetValue<string>() ?? string.Empty;
            if (isError != expectError)
            {
                throw new InvalidOperationException(
                    $"{tool} returned isError={isError}: {text}\n{response.ToJsonString()}"
                );
            }

            return text;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _input.Close();
                    await _process
                        .WaitForExitAsync(CancellationToken.None)
                        .WaitAsync(TimeSpan.FromSeconds(10))
                        .ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is TimeoutException or InvalidOperationException or IOException)
            {
                try
                {
                    if (!_process.HasExited)
                    {
                        _process.Kill(entireProcessTree: true);
                        _process.WaitForExit(2000);
                    }
                }
                catch (Exception inner)
                    when (inner is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }

            _ = _errors;
            _process.Dispose();
        }

        private async Task<JsonNode> SendAsync(JsonObject message, int id, CancellationToken ct)
        {
            await _input.WriteLineAsync(message.ToJsonString().AsMemory(), ct).ConfigureAwait(false);
            await _input.FlushAsync(ct).ConfigureAwait(false);
            while (true)
            {
                var line = await _output.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException(
                        "crybits mcp closed.\n" + await _errors.ConfigureAwait(false)
                    );
                var node = JsonNode.Parse(line);
                if (node is JsonObject answer && answer["id"]?.GetValue<int>() == id)
                {
                    if (answer["error"] is { } error)
                    {
                        throw new InvalidOperationException(error.ToJsonString());
                    }

                    return answer;
                }
            }
        }
    }

    private static async Task AssertToolError(Func<Task> action, string expected)
    {
        Exception? caught = null;
        try
        {
            await action();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ModelContextProtocol.McpException)
        {
            caught = exception;
        }

        Assert.NotNull(caught);
        Assert.Contains(expected, caught.Message, StringComparison.Ordinal);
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
        var source = Path.Combine(Root(), "samples", "StarterGame");
        var target = Directory.CreateTempSubdirectory("crybits-editor-tool-").FullName;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (
                Path.GetFileName(file).StartsWith(".crybits-probe-", StringComparison.Ordinal)
                || relative.Equals("modules", StringComparison.Ordinal)
                || relative.StartsWith("modules" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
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

    private static string Run(string program, string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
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
                // Git makes its objects read-only, and Windows refuses to delete a read-only file.
                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(folder, recursive: true);
            }
        }
        catch (IOException) { }
    }
}
