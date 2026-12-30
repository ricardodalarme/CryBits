using System.Collections.Immutable;
using System.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Maps.Thumbnails;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Map pictures for the map list, on the sample's maps.</summary>
public sealed class MapThumbnailTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public void A_hundred_maps_are_drawn_with_colour_and_quickly()
    {
        var content = EditorProjects.Open(_game).Snapshot;
        var images = new EditorAssetImageSource();
        images.Open(_game);
        var sheets = new Dictionary<AssetId, SheetColors?>();
        SheetColors? Sheet(AssetId id) =>
            sheets.TryGetValue(id, out var found)
                ? found
                : sheets[id] = images.TryGet(id, out var image) ? new SheetColors(image, content.Rules.TileSize) : null;
        var maps = content.Maps.Items.ToImmutableArray();
        foreach (var map in maps)
        {
            var picture = MapThumbnailRenderer.Render(map, Sheet);
            Assert.InRange(picture.Width, 1, MapThumbnailRenderer.MaxWidth);
            Assert.InRange(picture.Height, 1, MapThumbnailRenderer.MaxHeight);
            Assert.Contains(picture.Pixels.ToArray(), static value => value != 0);
        }

        var watch = Stopwatch.StartNew();
        var bytes = 0;
        for (var index = 0; index < 100; index++)
        {
            bytes += MapThumbnailRenderer.Render(maps[index % maps.Length], Sheet).Pixels.Length;
        }

        output.WriteLine($"100 maps: {watch.Elapsed.TotalMilliseconds:F1} ms, {bytes / 1024} KB");
    }

    [Fact]
    public Task A_picture_is_drawn_again_only_after_its_map_changes() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var services = new ServiceCollection();
            services.AddEditors(
                new EditorShellOptions
                {
                    ValidationDebounce = TimeSpan.Zero,
                    RecentProjectsFile = Path.Combine(_game, ".recent"),
                }
            );
            services.AddSingleton<IEditorDialogs>(new FakeEditorDialogs());
            using var provider = services.BuildServiceProvider();
            var editor = provider.GetRequiredService<EditorViewModel>();
            await editor.OpenProjectAsync(_game, ct);
            var shell = editor.Workspace!;
            var maps = (MapEditorViewModel)shell.Modules.Single(static module => module.Id == "maps");
            var thumbnails = maps.Explorer.Thumbnails!;
            var map = maps.Draft.Map!;

            var first = await thumbnails.GetAsync(map, ct);
            Assert.Same(first, await thumbnails.GetAsync(map, ct));
            Assert.Equal(1, thumbnails.Drawn);

            Assert.True(maps.Tiles.Erase(new(map.Definition.Bounds.X, map.Definition.Bounds.Y), false), maps.Status);
            Assert.NotSame(first, await thumbnails.GetAsync(maps.Draft.Map!, ct));
            Assert.Equal(2, thumbnails.Drawn);
        });
}
