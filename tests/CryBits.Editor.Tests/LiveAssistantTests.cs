using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Editor.Composition;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Live assistant connection, consent, activity banner, stop button, and single-step undo (E17-07).</summary>
public sealed class LiveAssistantTests
{
    [Fact]
    public Task Assistant_connects_after_user_agrees_creates_a_cave_and_one_undo_removes_it() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new ConfirmingDialogs(allow: true);
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var shell = provider.GetRequiredService<ShellViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();

                var ct = TestContext.Current.CancellationToken;
                await shell.OpenProjectAsync(folder, ct);
                AvaloniaTestHost.Pump();

                var maps = shell.Modules.OfType<MapEditorViewModel>().Single();
                var initialMaps = maps.Explorer.Choices.Count;
                Assert.False(shell.IsAssistantListening);
                Assert.False(shell.IsAssistantConnected);
                Assert.False(shell.IsAssistantBannerVisible);

                using var bridge = shell.EnableAssistant(window, headless: true);
                Assert.True(shell.IsAssistantListening);
                Assert.True(shell.IsAssistantBannerVisible);
                Assert.True(File.Exists(bridge.DescriptorFile));

                using var descriptor = JsonDocument.Parse(await File.ReadAllTextAsync(bridge.DescriptorFile, ct));
                var pipeName = descriptor.RootElement.GetProperty("pipe").GetString()!;
                var token = descriptor.RootElement.GetProperty("token").GetString()!;

                // Connect from a background task so the UI thread stays free to process consent and commands.
                await using var pipe = new NamedPipeClientStream(
                    ".",
                    pipeName,
                    PipeDirection.InOut,
                    PipeOptions.Asynchronous
                );
                await pipe.ConnectAsync(5000, ct);
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true)
                {
                    AutoFlush = true,
                };

                var connected = await SendAsync(
                    writer,
                    reader,
                    new JsonObject
                    {
                        ["command"] = "connect",
                        ["token"] = token,
                        ["client"] = "CaveHelper",
                    },
                    ct
                );
                Assert.True(connected["ok"]?.GetValue<bool>());
                Assert.Equal(1, dialogs.ConfirmCalls);
                Assert.True(shell.IsAssistantConnected);

                // Begin a grouped task, create a cave map, and paint tiles on it.
                var grouped = await SendAsync(
                    writer,
                    reader,
                    new JsonObject { ["command"] = "begin_group", ["label"] = "Making a cave" },
                    ct
                );
                Assert.True(grouped["ok"]?.GetValue<bool>());
                Assert.Contains("Making a cave", shell.AssistantActivity, StringComparison.Ordinal);

                var created = await SendAsync(
                    writer,
                    reader,
                    new JsonObject
                    {
                        ["command"] = "create_map",
                        ["name"] = "Cave",
                        ["width"] = 16,
                        ["height"] = 12,
                    },
                    ct
                );
                Assert.True(created["ok"]?.GetValue<bool>());
                Assert.Equal(initialMaps + 1, maps.Explorer.Choices.Count);
                Assert.Contains("Cave", maps.Explorer.Choices);

                var painted = await SendAsync(
                    writer,
                    reader,
                    new JsonObject
                    {
                        ["command"] = "paint_tiles",
                        ["x"] = 2,
                        ["y"] = 2,
                        ["width"] = 3,
                        ["height"] = 3,
                    },
                    ct
                );
                Assert.True(painted["ok"]?.GetValue<bool>());
                Assert.Contains("Painting", shell.AssistantActivity, StringComparison.Ordinal);
                Assert.True(shell.IsDirty);

                // Clicking Stop assistant disconnects the assistant immediately.
                Assert.True(shell.StopAssistantCommand.CanExecute(null));
                shell.StopAssistantCommand.Execute(null);
                AvaloniaTestHost.Pump();
                Assert.False(shell.IsAssistantConnected);
                Assert.False(shell.IsAssistantListening);
                Assert.False(shell.IsAssistantBannerVisible);
                Assert.False(File.Exists(bridge.DescriptorFile));

                // One Undo removes the entire cave (map + localization + all painted tiles).
                Assert.True(shell.UndoCommand.CanExecute(null));
                shell.Undo();
                AvaloniaTestHost.Pump();
                Assert.Equal(initialMaps, maps.Explorer.Choices.Count);
                Assert.DoesNotContain("Cave", maps.Explorer.Choices);
                Assert.False(shell.IsDirty);

                window.Close();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task Assistant_connection_is_refused_when_user_declines() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new ConfirmingDialogs(allow: false);
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var shell = provider.GetRequiredService<ShellViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();

                var ct = TestContext.Current.CancellationToken;
                await shell.OpenProjectAsync(folder, ct);
                AvaloniaTestHost.Pump();

                using var bridge = shell.EnableAssistant(window, headless: true);
                using var descriptor = JsonDocument.Parse(await File.ReadAllTextAsync(bridge.DescriptorFile, ct));
                var pipeName = descriptor.RootElement.GetProperty("pipe").GetString()!;
                var token = descriptor.RootElement.GetProperty("token").GetString()!;

                await using var pipe = new NamedPipeClientStream(
                    ".",
                    pipeName,
                    PipeDirection.InOut,
                    PipeOptions.Asynchronous
                );
                await pipe.ConnectAsync(5000, ct);
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true)
                {
                    AutoFlush = true,
                };

                var reply = await SendAsync(
                    writer,
                    reader,
                    new JsonObject
                    {
                        ["command"] = "connect",
                        ["token"] = token,
                        ["client"] = "UnwantedBot",
                    },
                    ct
                );
                Assert.False(reply["ok"]?.GetValue<bool>());
                Assert.Contains(
                    "declined",
                    (string?)reply["error"] ?? string.Empty,
                    StringComparison.OrdinalIgnoreCase
                );
                Assert.Equal(1, dialogs.ConfirmCalls);
                Assert.False(shell.IsAssistantConnected);

                shell.StopAssistant();
                window.Close();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    private static async Task<JsonObject> SendAsync(
        StreamWriter writer,
        StreamReader reader,
        JsonObject request,
        CancellationToken ct
    )
    {
        var line = await Task.Run(
            async () =>
            {
                await writer.WriteLineAsync(request.ToJsonString().AsMemory(), ct).ConfigureAwait(false);
                return await reader.ReadLineAsync(ct).ConfigureAwait(false);
            },
            ct
        );
        Assert.NotNull(line);
        return JsonNode.Parse(line!)!.AsObject();
    }

    private sealed class ConfirmingDialogs(bool allow) : IEditorDialogs
    {
        public int ConfirmCalls { get; private set; }

        public Task ShowBlockingErrorAsync(string title, string message, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct = default)
        {
            ConfirmCalls++;
            return Task.FromResult(allow);
        }

        public Task<string?> PickFolderAsync(string title, CancellationToken ct = default) =>
            Task.FromResult<string?>(null);
    }
}
