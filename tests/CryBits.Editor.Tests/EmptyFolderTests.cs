using Avalonia.Headless;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>A game maker builds a small game from an empty folder with nothing but the editor.</summary>
public sealed class EmptyFolderTests : IDisposable
{
    private readonly string _starter = StarterGameCopy.Create();
    private readonly string _game = Directory.CreateTempSubdirectory("crybits-empty-").FullName;

    public void Dispose()
    {
        Directory.Delete(_starter, recursive: true);
        Directory.Delete(_game, recursive: true);
    }

    [Fact]
    public Task A_small_game_is_built_saved_and_reopened() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var dialogs = new FakeEditorDialogs();
            var services = new ServiceCollection();
            services.AddEditors(
                new EditorShellOptions
                {
                    ValidationDebounce = TimeSpan.Zero,
                    RecentProjectsFile = Path.Combine(_starter, ".recent"),
                }
            );
            services.AddSingleton<IEditorDialogs>(dialogs);
            using var provider = services.BuildServiceProvider();
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            await editor.NewProjectAsync(_game, ct);
            var shell = editor.Workspace!;
            var maps = Module<MapEditorViewModel>(shell);
            var tilesets = Module<TilesetEditorViewModel>(shell);
            var definitions = Module<DefinitionEditorViewModel>(shell);

            await shell.Assets.ImportAssetAsync(
                Path.Combine(_starter, "assets/textures/tiles-nature.png"),
                AssetUse.Tiles
            );
            await shell.Assets.ImportAssetAsync(
                Path.Combine(_starter, "assets/sprites/knight.png"),
                AssetUse.Character
            );
            await shell.Assets.ImportAssetAsync(Path.Combine(_starter, "assets/icons/gold.png"), AssetUse.Icon);
            Assert.Empty(dialogs.Errors);

            tilesets.Creator.NewName = "Meadow";
            tilesets.Creator.NewImage = tilesets.Creator.Images.Single(static image =>
                image.Label == "tiles-nature.png"
            );
            Assert.True(tilesets.Creator.CreateTileset(), tilesets.Status);

            maps.Explorer.NewMapName = "First village";
            maps.Explorer.NewMapWidth = 20;
            maps.Explorer.NewMapHeight = 14;
            Assert.True(maps.Explorer.CreateMap(), maps.Status);
            Assert.Equal("Meadow", Assert.Single(maps.Brush.Entries).DisplayText);
            maps.Brush.SourceX = 32;
            for (var x = 0; x < 20; x++)
            {
                for (var y = 0; y < 14; y++)
                {
                    Assert.True(maps.Tiles.Paint(new TilePosition(x, y), continueStroke: false), maps.Status);
                }
            }

            SetMapProperty(maps, "Environment.Darkness", 40);
            SetMapProperty(maps, "Environment.Indoors", true);
            shell.Undo();
            Assert.False(maps.Draft.Map!.Definition.Environment.Indoors);
            shell.Redo();

            definitions.SelectedKind = ContentType.Of<ClassDefinition>();
            definitions.StartNew();
            var hero = definitions.Form<ClassDefinition>();
            hero.SetValue("Name", "Hero");
            hero.SetValue(
                "Sprite",
                hero.ChoicesOf("Sprite")
                    .Single(static option => option.ToString()!.Contains("knight", StringComparison.Ordinal))
            );
            hero.SetValue("StartMap", hero.ChoicesOf("StartMap")[0]);
            hero.SetValue("StartPosition.X", 5);
            hero.SetValue("StartPosition.Y", 5);
            hero.SetValue("BaseVitals.Hp", 100);
            hero.SetValue("BaseVitals.MaxHp", 100);
            Assert.Single(definitions.Definitions);

            definitions.SelectedKind = ContentType.Of<ItemDefinition>();
            var potion = definitions.Form<ItemDefinition>();
            var modifiers = (PropertyGridListValue)potion.GetValue("Modifiers")!;
            var modifierRows = modifiers
                .Rows.Select(static row => new PropertyGridListRow([.. row.Values]))
                .Append(new PropertyGridListRow([AttributeKind.Strength, 2]))
                .ToArray();
            potion.SetValue("Modifiers", new PropertyGridListValue(modifierRows));
            potion.SetValue("Name", "Strong potion");

            definitions.SelectedKind = ContentType.Of<NpcDefinition>();
            definitions.StartNew();
            var guard = definitions.Form<NpcDefinition>();
            guard.SetValue("Name", "Guard");
            guard.SetValue("Dialogue", "Stay on the path.");
            guard.SetValue(
                "Sprite",
                guard
                    .ChoicesOf("Sprite")
                    .Single(static option => option.ToString()!.Contains("knight", StringComparison.Ordinal))
            );
            guard.SetValue("Vitals.Hp", 10);
            guard.SetValue("Vitals.MaxHp", 10);
            Assert.Single(definitions.Definitions);

            definitions.SelectedKind = ContentType.Of<ShopDefinition>();
            definitions.StartNew();
            var shop = definitions.Form<ShopDefinition>();
            shop.SetValue("Name", "Blacksmith");
            var itemChoice = shop.Field("Items").ListColumns![0].Choices!.First(static choice => !choice.IsNone);
            shop.SetValue("Items", new PropertyGridListValue([new PropertyGridListRow([itemChoice, 10, 5])]));
            Assert.Single(definitions.Definitions);

            maps.ActiveTool = MapToolKind.Npc;
            Assert.True(maps.Placements.PlaceNpc(new TilePosition(8, 6), maps.Npcs.Selected!.Value), maps.Status);
            await shell.Projects.SaveAsync(ct);
            Assert.True(
                shell.StatusMessage == "Saved.",
                $"{shell.StatusMessage} {string.Join(" | ", shell.Checking.Diagnostics.Select(static item => item.Message))}"
            );

            var saved = EditorProjects.Open(_game).Snapshot;
            var map = Assert.Single(saved.Maps.Items);
            Assert.Equal(40, map.Definition.Environment.Darkness);
            Assert.Single(map.Definition.Npcs);
            Assert.Equal("First village", saved.Localization.Get(map.Definition.Name));
            Assert.Equal(2, saved.Definitions.Items.Items.Single().Modifiers.Single().Amount);
            Assert.Equal(
                "Stay on the path.",
                saved.Localization.Get(saved.Definitions.Npcs.Items.Single().Dialogue!.Value)
            );
            var savedShop = saved.Definitions.Shops.Items.Single();
            Assert.Equal("Blacksmith", saved.Localization.Get(savedShop.Name));
            Assert.Single(savedShop.Items);

            // The gold picture was never used, so it can be taken out again; the sprite cannot.
            var assets = shell.AssetsModule;
            await shell.Assets.RemoveAssetAsync(assets.Rows.Single(static row => row.Path == "sprites/knight.png").Id);
            Assert.Contains("referenced", shell.StatusMessage, StringComparison.Ordinal);
            await shell.Assets.RemoveAssetAsync(assets.Rows.Single(static row => row.Path == "icons/gold.png").Id);
            Assert.False(File.Exists(Path.Combine(_game, "assets/icons/gold.png")));
            EditorProjects.Open(_game);

            maps.ActiveTool = MapToolKind.Paint;
            Screenshot(window, shell, "maps");
            definitions.SelectedKind = ContentType.Of<ItemDefinition>();
            Screenshot(window, shell, "definitions");
            Screenshot(window, shell, "tilesets");
            Screenshot(window, shell, "assets");
            window.Close();
        });

    private static T Module<T>(ShellViewModel shell) => shell.Modules.OfType<T>().Single();

    private static void SetMapProperty(MapEditorViewModel maps, string property, object? value)
    {
        var adapter = maps.Properties.Adapter!;
        var descriptor = adapter.GetProperties()[property]!;
        descriptor.SetValue(adapter, value);
    }

    private static void Screenshot(ShellWindow window, ShellViewModel shell, string module)
    {
        shell.SelectedModule = shell.Modules.Single(candidate => candidate.Id == module);
        AvaloniaTestHost.Pump();
        var frame = window.CaptureRenderedFrame();
        if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
        {
            frame?.Save(
                Path.Combine(folder, $"empty-{module}.png"),
                new Avalonia.Media.Imaging.PngBitmapEncoderOptions()
            );
        }
    }
}
