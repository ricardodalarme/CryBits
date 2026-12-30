using Avalonia.Headless;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace CryBits.Editor.Tests;

/// <summary>Editing a project folder with no service running.</summary>
public sealed class ProjectFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "crybits-project-" + Guid.NewGuid().ToString("N"));
    private readonly FakeEditorDialogs _dialogs = new();

    private string Game => Path.Combine(_root, "game");

    private string PotionFile => Path.Combine(Game, "definitions", "items", "health-potion.json");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public Task Changing_a_price_and_saving_changes_one_line() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(Game, ct);
            var shell = editor.Workspace!;
            Assert.Empty(_dialogs.Errors);
            var before = Snapshot();

            SetPrice(shell, 40);
            await shell.Projects.SaveAsync(ct);

            Assert.Equal("Saved.", shell.StatusMessage);
            var after = Snapshot();
            Assert.Equal(before.Keys, after.Keys);
            var file = Assert.Single(before.Keys, key => before[key] != after[key]);
            var changed = before[file]
                .Split('\n')
                .Zip(after[file].Split('\n'))
                .Where(pair => pair.First != pair.Second);
            Assert.Equal("      \"price\": 40,", Assert.Single(changed).Second);

            await editor.OpenProjectAsync(Game, ct);
            shell = editor.Workspace!;
            SelectPotion(shell);
            Assert.Equal(40, Module(shell).Form<ItemDefinition>().GetValue("Price"));
            Assert.Equal([Path.GetFullPath(Game)], editor.Start.Projects.Select(static row => row.Path));
        });

    [Fact]
    public Task Imported_files_land_in_the_folder_and_keep_unsaved_edits() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(Game, ct);
            var shell = editor.Workspace!;
            SetPrice(shell, 40);
            var picture = Path.Combine(_root, "hero.png");
            File.WriteAllBytes(picture, Picture(96, 128));
            var sound = Path.Combine(_root, "hit.wav");
            File.WriteAllBytes(sound, Wave());

            await shell.Assets.ImportAssetAsync(picture, AssetUse.Character);
            await shell.Assets.ImportAssetAsync(picture, AssetUse.Character);
            await shell.Assets.ImportAssetAsync(sound, AssetUse.Sound);

            Assert.Empty(_dialogs.Errors);
            Assert.True(File.Exists(Path.Combine(Game, "assets", "sprites", "hero-2.png")));
            Assert.True(File.Exists(Path.Combine(Game, "assets", "sounds", "hit.wav")));
            Assert.Contains(shell.AssetsModule.Rows, row => row.Path == "sprites/hero.png");
            Assert.True(shell.Checking.IsDirty);
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);
            Assert.Contains("\"price\": 40", File.ReadAllText(PotionFile));
            var assets = EditorProjects.Open(Game).Snapshot.Assets.Items;
            Assert.Equal(2, assets.Count(asset => asset.Frames.Length == 12));
            Assert.Single(assets, asset => asset.Kind == AssetKind.Sound);
        });

    [Fact]
    public Task An_import_the_game_cannot_use_changes_nothing() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(Game, ct);
            var shell = editor.Workspace!;
            var picture = Path.Combine(_root, "odd.png");
            File.WriteAllBytes(picture, Picture(101, 103));
            var before = Snapshot();

            await shell.Assets.ImportAssetAsync(picture, AssetUse.Character);

            Assert.Single(_dialogs.Errors);
            Assert.Equal(before, Snapshot());
        });

    [Fact]
    public Task An_import_that_cannot_write_the_manifest_leaves_the_folder_as_it_was() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(Game, ct);
            var shell = editor.Workspace!;
            var picture = Path.Combine(_root, "tiles.png");
            File.WriteAllBytes(picture, Picture(64, 64));
            var blocker = Path.Combine(Game, "assets.json.tmp");
            Directory.CreateDirectory(blocker);
            var before = Snapshot();

            await shell.Assets.ImportAssetAsync(picture, AssetUse.Tiles);

            Assert.Single(_dialogs.Errors);
            Assert.Equal(before, Snapshot());
            Directory.Delete(blocker);
            await shell.Assets.ImportAssetAsync(picture, AssetUse.Tiles);
            Assert.Single(_dialogs.Errors);
            Assert.Single(shell.AssetsModule.Rows, row => row.Path == "textures/tiles.png");
        });

    private static byte[] Picture(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] Wave()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + 200);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(16000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(200);
        writer.Write(new byte[200]);
        writer.Flush();
        return stream.ToArray();
    }

    [Fact]
    public Task Text_split_over_files_is_saved_where_each_key_lives() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(Game, ct);
            var shell = editor.Workspace!;
            var first = Path.Combine(Game, "localization", "en.json");
            var second = Path.Combine(Game, "localization", "more.json");
            File.WriteAllText(
                second, /*lang=json,strict*/
                "{\n  \"locale\": \"en\",\n  \"entries\": { \"a\": \"A\", \"b\": \"B\" }\n}\n"
            );
            var untouched = File.ReadAllText(first);
            var folder = EditorProjects.Open(Game);

            folder.Save(With(folder.Snapshot, "en", ("a", "changed"), ("b", null)));

            Assert.Equal(untouched, File.ReadAllText(first));
            var reopened = EditorProjects.Open(Game).Snapshot.Localization;
            Assert.Equal("changed", reopened.Get(new LocalizationKey("a")));
            Assert.False(reopened.TryGet(new LocalizationKey("b"), out _));
        });

    [Fact]
    public Task A_new_locale_does_not_replace_a_file_of_another() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(Game, TestContext.Current.CancellationToken);
            var shell = editor.Workspace!;
            var taken = Path.Combine(Game, "localization", "fr.json");
            var german = /*lang=json,strict*/
                "{ \"locale\": \"de\", \"entries\": { \"a\": \"A\" } }";
            File.WriteAllText(taken, german);
            var folder = EditorProjects.Open(Game);

            folder.Save(With(folder.Snapshot, "fr", ("a", "Ah")));

            Assert.Equal(german, File.ReadAllText(taken));
            Assert.Equal("Ah", EditorProjects.Open(Game).Snapshot.Localization.Get(new LocalizationKey("a"), "fr"));
        });

    private static ContentSnapshot With(
        ContentSnapshot snapshot,
        string locale,
        params (string Key, string? Text)[] changes
    )
    {
        var entries = snapshot.Localization.Locales.TryGetValue(locale, out var catalog) ? catalog.Entries : [];
        foreach (var (key, text) in changes)
        {
            entries = text is null
                ? entries.Remove(new LocalizationKey(key))
                : entries.SetItem(new LocalizationKey(key), text);
        }

        return new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            snapshot.Definitions,
            snapshot.Maps,
            snapshot.Assets,
            snapshot.Rules,
            new LocalizationSet(
                snapshot.Localization.Locales.SetItem(locale, new LocalizationCatalog(locale, entries)),
                snapshot.Localization.FallbackLocale
            )
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_file_changed_outside_is_only_written_after_asking(bool confirm) =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(Game, ct);
            var shell = editor.Workspace!;
            SetPrice(shell, 40);
            var outside = File.ReadAllText(PotionFile).Replace("\"maxStack\": 99", "\"maxStack\": 12");
            File.WriteAllText(PotionFile, outside);
            _dialogs.ConfirmResult = confirm;

            await shell.Projects.SaveAsync(ct);

            Assert.Contains("health-potion.json", Assert.Single(_dialogs.Confirmations).Message);
            Assert.Equal(
                confirm ? outside.Replace("\"price\": 25", "\"price\": 40") : outside,
                File.ReadAllText(PotionFile)
            );
        });

    [Fact]
    public Task A_folder_with_files_is_not_overwritten_by_new() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            Directory.CreateDirectory(Game);
            File.WriteAllText(Path.Combine(Game, "keep.txt"), "mine");
            using var provider = Build(out var editor);

            await editor.NewProjectAsync(Game, TestContext.Current.CancellationToken);

            Assert.Contains("not empty", editor.Start.Error);
            Assert.Null(editor.Workspace);
            Assert.Single(Directory.EnumerateFileSystemEntries(Game));
        });

    [Fact]
    public Task The_open_project_renders() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            await editor.NewProjectAsync(Game, TestContext.Current.CancellationToken);
            var shell = editor.Workspace!;
            shell.SelectedModule = shell.Modules.Single(static module => module.Id == "definitions");
            SetPrice(shell, 40);
            AvaloniaTestHost.Pump();

            var frame = window.CaptureRenderedFrame();
            if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOT") is { } path)
            {
                frame!.Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }

            window.Close();
        });

    private static DefinitionEditorViewModel Module(ShellViewModel shell) =>
        (DefinitionEditorViewModel)shell.Modules.Single(static module => module.Id == "definitions");

    private static void SelectPotion(ShellViewModel shell) =>
        Assert.True(
            Module(shell)
                .Select(
                    DocumentPath.Definition(
                        new ContentId<ItemDefinition>(Guid.Parse("7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02"))
                    )
                )
        );

    private static void SetPrice(ShellViewModel shell, int price)
    {
        SelectPotion(shell);
        Module(shell).Form<ItemDefinition>().SetValue("Price", price);
    }

    private SortedDictionary<string, string> Snapshot() =>
        new(
            Directory
                .EnumerateFiles(Game, "*", SearchOption.AllDirectories)
                .ToDictionary(file => file, File.ReadAllText),
            StringComparer.Ordinal
        );

    private ServiceProvider Build(out EditorViewModel editor)
    {
        var services = new ServiceCollection();
        services.AddSingleton(
            new EditorShellOptions
            {
                ValidationDebounce = TimeSpan.Zero,
                RecentProjectsFile = Path.Combine(_root, "recent.txt"),
            }
        );
        services.AddSingleton<IEditorDialogs>(_dialogs);
        services.AddSingleton<EditorViewModel>();
        services.AddSingleton<ShellWindow>();
        var provider = services.BuildServiceProvider();
        editor = provider.GetRequiredService<EditorViewModel>();
        return provider;
    }
}
