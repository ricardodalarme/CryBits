using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Headless;
using Avalonia.Threading;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Panels.Agent;

/// <summary>
/// The headless editor process: a private JSON-lines pipe on standard input and output (ADR-084).
/// </summary>
/// <remarks>
/// Standard output carries only replies prefixed with <c>@editor </c>; every other line goes to standard
/// error. One process serves one project, so two agents can work at the same time on different projects.
/// </remarks>
public static class EditorAgentHost
{
    private const string ReplyPrefix = "@editor ";

    /// <summary>Runs the editor agent until its input closes or it receives <c>close</c>.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(string[] args)
    {
        var replies = Console.Out;
        Console.SetOut(Console.Error);
        var session = HeadlessUnitTestSession.StartNew(
            typeof(EditorHeadlessEntryPoint),
            AvaloniaTestIsolationLevel.PerAssembly
        );
        HostState? state = null;
        try
        {
            state = await session.Dispatch(CreateState, CancellationToken.None).ConfigureAwait(false);
            while (true)
            {
                var line = await Console.In.ReadLineAsync().ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                JsonDocument request;
                try
                {
                    request = JsonDocument.Parse(line);
                }
                catch (JsonException exception)
                {
                    Write(
                        replies,
                        new JsonObject { ["ok"] = false, ["error"] = "Invalid JSON request: " + exception.Message }
                    );
                    continue;
                }

                using (request)
                {
                    try
                    {
                        var command = request.RootElement.TryGetProperty("command", out var commandElement)
                            ? commandElement.GetString() ?? string.Empty
                            : string.Empty;
                        if (string.Equals(command, "picture", StringComparison.Ordinal))
                        {
                            var path = request.RootElement.TryGetProperty("path", out var pathElement)
                                ? pathElement.GetString() ?? string.Empty
                                : string.Empty;
                            if (string.IsNullOrWhiteSpace(path))
                            {
                                throw new InvalidOperationException("picture: a path is required.");
                            }

                            var bytes = await session
                                .Dispatch(() => state.Agent.Picture(), CancellationToken.None)
                                .ConfigureAwait(false);
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                            await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
                            Write(
                                replies,
                                new JsonObject
                                {
                                    ["ok"] = true,
                                    ["result"] = new JsonObject { ["path"] = Path.GetFullPath(path) },
                                }
                            );
                            continue;
                        }

                        if (string.Equals(command, "close", StringComparison.Ordinal))
                        {
                            Write(
                                replies,
                                new JsonObject
                                {
                                    ["ok"] = true,
                                    ["result"] = new JsonObject { ["closed"] = true },
                                }
                            );
                            break;
                        }

                        var result = await session
                            .Dispatch(() => state.ExecuteAsync(command, request.RootElement), CancellationToken.None)
                            .ConfigureAwait(false);
                        Write(replies, new JsonObject { ["ok"] = true, ["result"] = result });
                    }
                    catch (Exception exception)
                        when (exception
                                is InvalidOperationException
                                    or TimeoutException
                                    or IOException
                                    or UnauthorizedAccessException
                                    or ArgumentException
                        )
                    {
                        Write(replies, new JsonObject { ["ok"] = false, ["error"] = exception.Message });
                    }
                }
            }
        }
        finally
        {
            if (state is not null)
            {
                await session.Dispatch(state.Dispose, CancellationToken.None).ConfigureAwait(false);
            }

            await replies.FlushAsync().ConfigureAwait(false);
        }

        return 0;
    }

    private static HostState CreateState()
    {
        var dialogs = new EditorAgentDialogs();
        var options = new EditorShellOptions
        {
            RecentProjectsFile = null,
            ValidationDebounce = TimeSpan.FromMilliseconds(50),
        };
        var provider = EditorComposition.Build(options, dialogs);
        var editor = provider.GetRequiredService<EditorViewModel>();
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var agent = new EditorAgent(window, editor, dialogs);
        return new HostState(
            provider,
            window,
            editor,
            agent,
            new EditorAgentCommands(agent, editor, dialogs, allowOpen: true)
        );
    }

    private static void Write(TextWriter output, JsonNode reply)
    {
        output.WriteLine(ReplyPrefix + reply.ToJsonString());
        output.Flush();
    }

    private sealed class HostState : IDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly ShellWindow _window;
        private readonly EditorViewModel _editor;
        private readonly EditorAgentCommands _commands;

        public HostState(
            ServiceProvider provider,
            ShellWindow window,
            EditorViewModel editor,
            EditorAgent agent,
            EditorAgentCommands commands
        )
        {
            _provider = provider;
            _window = window;
            _editor = editor;
            Agent = agent;
            _commands = commands;
        }

        public EditorAgent Agent { get; }

        public async Task<JsonNode> ExecuteAsync(string command, JsonElement request)
        {
            // Nothing activates a headless window, so each command looks for itself.
            if (command != "open" && _editor.Workspace is { } workspace)
            {
                await workspace.Projects.ReloadIfChangedOutsideAsync().ConfigureAwait(true);
            }

            return await _commands.ExecuteAsync(command, request).ConfigureAwait(true);
        }

        public void Dispose()
        {
            try
            {
                _window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            catch (InvalidOperationException) { }

            _provider.Dispose();
        }
    }
}
