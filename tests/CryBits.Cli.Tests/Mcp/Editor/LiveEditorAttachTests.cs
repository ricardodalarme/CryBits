using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Cli.Mcp;
using CryBits.Cli.Mcp.Editor;
using ModelContextProtocol;

namespace CryBits.Cli.Tests.Mcp.Editor;

/// <summary>Attaching MCP editor tools to an already-open live editor window (E17-07).</summary>
public sealed class LiveEditorAttachTests
{
    [Fact]
    public async Task Attach_reports_a_clear_error_when_no_open_editor_is_listening()
    {
        var project = Directory.CreateTempSubdirectory("crybits-live-missing-").FullName;
        try
        {
            var repo = new Repository(ContentTestClient.FindRoot());
            await using var sessions = new EditorSessionRegistry(repo);
            var tools = new EditorTools(repo, sessions);

            var error = await Assert.ThrowsAsync<McpException>(() =>
                tools.Attach(project, "TestAssistant", TestContext.Current.CancellationToken)
            );
            Assert.Contains(
                "No open editor is accepting assistant connections",
                error.Message,
                StringComparison.Ordinal
            );
        }
        finally
        {
            TestFolders.Delete(project);
        }
    }

    [Fact]
    public async Task Attach_connects_over_the_live_pipe_runs_grouped_map_commands_and_disconnects()
    {
        var project = Directory.CreateTempSubdirectory("crybits-live-attach-").FullName;
        var descriptorPath = EditorConnection.DescriptorPath(project);
        var pipeName = "cbt-" + Guid.NewGuid().ToString("N")[..12];
        const string Token = "test-secret-token";
        var received = new List<string>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(descriptorPath)!);
            await File.WriteAllTextAsync(
                descriptorPath,
                new JsonObject
                {
                    ["pipe"] = pipeName,
                    ["project"] = project,
                    ["pid"] = Environment.ProcessId,
                    ["token"] = Token,
                }.ToJsonString(),
                cts.Token
            );

            var serverTask = Task.Run(
                async () =>
                {
                    await using var server = new NamedPipeServerStream(
                        pipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
                    );
                    await server.WaitForConnectionAsync(cts.Token);
                    try
                    {
                        using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                        await using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true)
                        {
                            AutoFlush = true,
                        };

                        while (await reader.ReadLineAsync(cts.Token) is { } line)
                        {
                            using var doc = JsonDocument.Parse(line);
                            var command = doc.RootElement.GetProperty("command").GetString()!;
                            received.Add(command);
                            if (command == "connect")
                            {
                                Assert.Equal(Token, doc.RootElement.GetProperty("token").GetString());
                                await writer.WriteLineAsync(
                                    new JsonObject
                                    {
                                        ["ok"] = true,
                                        ["result"] = new JsonObject
                                        {
                                            ["state"] = new JsonObject { ["project"] = project, ["dirty"] = false },
                                            ["controls"] = new JsonArray(),
                                        },
                                    }.ToJsonString()
                                );
                            }
                            else if (command == "disconnect")
                            {
                                break;
                            }
                            else
                            {
                                await writer.WriteLineAsync(
                                    new JsonObject
                                    {
                                        ["ok"] = true,
                                        ["result"] = new JsonObject { ["state"] = new JsonObject { ["dirty"] = true } },
                                    }.ToJsonString()
                                );
                            }
                        }
                    }
                    catch (IOException)
                    {
                        // Client closed the pipe immediately after sending disconnect.
                    }
                },
                cts.Token
            );

            var repo = new Repository(ContentTestClient.FindRoot());
            await using var sessions = new EditorSessionRegistry(repo);
            var tools = new EditorTools(repo, sessions);

            var attached = await tools.Attach(project, "CaveBot", cts.Token);
            Assert.Contains("project=" + project, attached, StringComparison.Ordinal);

            var grouped = await tools.BeginGroup("Making a cave", cts.Token, project);
            Assert.Contains("Making a cave", grouped, StringComparison.Ordinal);

            var created = await tools.CreateMap("Cave", 16, 12, cts.Token, project);
            Assert.Contains("dirty=true", created, StringComparison.Ordinal);

            var painted = await tools.PaintTiles(1, 1, 4, 4, 0, 0, "", cts.Token, project);
            Assert.Contains("dirty=true", painted, StringComparison.Ordinal);

            await tools.AddLayer("Roof", "fringe", cts.Token, project);
            await tools.ChangeLayer("Roof", "Shade", "", "up", cts.Token, project);
            await tools.RemoveLayer("Shade", cts.Token, project);

            var ended = await tools.EndGroup(cts.Token, project);
            Assert.Contains("ended", ended, StringComparison.Ordinal);

            var closed = await tools.Close(cts.Token, project);
            Assert.Equal("closed", closed);

            await serverTask.WaitAsync(TimeSpan.FromSeconds(5), cts.Token);
            Assert.Equal(
                [
                    "connect",
                    "begin_group",
                    "create_map",
                    "paint_tiles",
                    "add_layer",
                    "change_layer",
                    "remove_layer",
                    "end_group",
                    "disconnect",
                ],
                received
            );
        }
        finally
        {
            if (File.Exists(descriptorPath))
            {
                File.Delete(descriptorPath);
            }

            TestFolders.Delete(project);
        }
    }
}
