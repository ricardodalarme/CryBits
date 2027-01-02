using Avalonia.Headless;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Rules;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The starter game opens in the editor, and its maps and rules save back as small diffs.</summary>
public sealed class StarterGameEditingTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => TestFolders.Delete(_game);

    [Theory]
    [InlineData("village")]
    [InlineData("wilds")]
    [InlineData("cave")]
    public void Undoing_a_painted_tile_and_saving_restores_the_map_file(string name)
    {
        var folder = EditorProjects.Open(_game);
        var map = folder.Snapshot.Maps.Items.Single(map => map.Definition.Name.Value == $"map.{name}.name");
        var before = Read();
        var chunk = new ChunkCoord(0, 0);
        var original = map.GetChunk(chunk).Layer(MapLayer.Defaults[0].Id)[0];
        SetTileEdit Paint(MapTile tile) => new(map.Definition.Id, chunk, MapLayer.Defaults[0].Id, 0, tile);

        folder.Save(Apply(folder.Snapshot, Paint(new MapTile(1, 32, 32, TileFlags.FlipX))));
        Assert.NotEqual(before[$"maps/{name}.json"], Read()[$"maps/{name}.json"]);
        folder = EditorProjects.Open(_game);
        folder.Save(Apply(folder.Snapshot, Paint(original)));

        Assert.Equal(before, Read());
    }

    [Fact]
    public void Painting_a_tile_and_a_rule_changes_only_those_lines()
    {
        var folder = EditorProjects.Open(_game);
        var village = folder.Snapshot.Maps.Items.Single(static map => map.Definition.Name.Value == "map.village.name");
        var before = Read();
        var rules = folder.Snapshot.Rules;
        var draft = Apply(
            folder.Snapshot,
            new SetTileEdit(
                village.Definition.Id,
                new ChunkCoord(0, 0),
                MapLayer.Defaults[0].Id,
                5 * 32 + 5,
                new MapTile(0, 64, 0, TileFlags.None)
            ),
            new SetCollisionEdit(village.Definition.Id, new ChunkCoord(0, 0), 5 * 32 + 5, true),
            new SetRuleEdit(rules with { Loot = new LootRules(2000) })
        );

        var written = folder.Save(draft);

        Assert.Equal(["maps/village.json", "rules.json"], written);
        var after = Read();
        Assert.Single(Changed(before["rules.json"], after["rules.json"]));
        Assert.InRange(
            after["maps/village.json"].Split('\n').Except(before["maps/village.json"].Split('\n')).Count(),
            1,
            4
        );
        var reopened = EditorProjects.Open(_game).Snapshot;
        Assert.Equal(2000, reopened.Rules.Loot.GlobalChanceMultiplierPerMille);
        var chunk = reopened
            .Maps.Items.Single(map => map.Definition.Id == village.Definition.Id)
            .GetChunk(new ChunkCoord(0, 0));
        Assert.Equal(64, chunk.Layer(MapLayer.Defaults[0].Id)[5 * 32 + 5].SourceX);
        Assert.True(chunk.Collision.IsBlocked(5, 5));
    }

    [Fact]
    public Task The_editor_shows_the_maps_and_saves_a_painted_tile_and_a_rule() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var dialogs = new FakeEditorDialogs();
            var services = new ServiceCollection();
            services.AddEditors(
                new EditorShellOptions
                {
                    ValidationDebounce = TimeSpan.Zero,
                    RecentProjectsFile = Path.Combine(_game, ".recent"),
                }
            );
            services.AddSingleton<IEditorDialogs>(dialogs);
            using var provider = services.BuildServiceProvider();
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();

            await editor.OpenProjectAsync(_game, ct);
            var shell = editor.Workspace!;
            AvaloniaTestHost.Pump();

            Assert.Empty(dialogs.Errors);
            Assert.Empty(shell.Checking.Diagnostics);
            var maps = (MapEditorViewModel)shell.Modules.Single(static module => module.Id == "maps");
            Assert.Equal(
                ["Clearing village", "Cyclops cave", "Old wilds", "Village house"],
                maps.Explorer.Choices.Order(StringComparer.Ordinal)
            );
            Assert.Contains("Nature", maps.Brush.Entries.Select(static entry => entry.DisplayText));
            Assert.NotNull(maps.Brush.Image);
            Screenshot(window, "maps");

            maps.Brush.SelectedIndex = 1;
            maps.Brush.SourceX = 32;
            Assert.Contains("cell 2,0", maps.Brush.Summary);
            Assert.True(maps.Tiles.Paint(new TilePosition(3, 3), continueStroke: false));
            var rules = (RulesEditorViewModel)shell.Modules.Single(static module => module.Id == "rules");
            var damage = rules.Fields.Single(static field => field.Label == "Base damage");
            shell.SelectedModule = rules;
            AvaloniaTestHost.Pump();
            damage.Value = 12;
            AvaloniaTestHost.Pump();
            Assert.Equal(12, damage.Value);
            Screenshot(window, "rules");
            await shell.Projects.SaveAsync(ct);

            Assert.Equal("Saved.", shell.StatusMessage);
            Assert.Contains("\"baseDamage\": 12", File.ReadAllText(Path.Combine(_game, "rules.json")));
            var saved = EditorProjects.Open(_game).Snapshot;
            Assert.Contains(saved.Maps.Items, map =>
                map.GetChunk(new ChunkCoord(0, 0)).Layer(MapLayer.Defaults[0].Id)[3 * 32 + 3]
                    is { AssetIndex: 2, SourceX: 32 }
            );
            window.Close();
        });

    private static void Screenshot(ShellWindow window, string name)
    {
        var frame = window.CaptureRenderedFrame();
        if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
        {
            frame?.Save(
                Path.Combine(folder, $"editor-{name}.png"),
                new Avalonia.Media.Imaging.PngBitmapEncoderOptions()
            );
        }
    }

    private static ContentSnapshot Apply(ContentSnapshot snapshot, params WorkspaceEdit[] edits)
    {
        var workspace = new ProjectSession(snapshot);
        foreach (var edit in edits)
        {
            workspace.Apply(edit);
        }

        return workspace.BuildDraftSnapshot();
    }

    private static IEnumerable<(string, string)> Changed(string before, string after) =>
        before.Split('\n').Zip(after.Split('\n')).Where(static pair => pair.First != pair.Second);

    private Dictionary<string, string> Read() =>
        Directory
            .EnumerateFiles(_game, "*.json", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(_game, file).Replace('\\', '/'), File.ReadAllText);
}
