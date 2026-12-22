using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Folders;
using CryBits.Core.Ids;
using CryBits.Editors.Modules.Definitions;
using CryBits.Editors.Modules.Tilesets;
using CryBits.Editors.Services;
using CryBits.Editors.ViewModels;
using CryBits.Editors.Views;
using Avalonia.Headless;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Immutable;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>Editing a project folder with no service running.</summary>
public sealed class ProjectFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "crybits-project-" + Guid.NewGuid().ToString("N"));
    private readonly FakeEditorDialogs _dialogs = new();

    private string Game => Path.Combine(_root, "game");

    private string PotionFile => Path.Combine(Game, "definitions", "health-potion.json");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public Task Changing_a_price_and_saving_changes_one_line() => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        using var provider = Build(out var shell);
        await shell.NewProjectAsync(Game, ct);
        Assert.Empty(_dialogs.Errors);
        var before = Snapshot();

        SetPrice(shell, 40);
        await shell.SaveAsync(ct);

        Assert.Equal("Saved.", shell.StatusMessage);
        var after = Snapshot();
        Assert.Equal(before.Keys, after.Keys);
        var file = Assert.Single(before.Keys, key => before[key] != after[key]);
        var changed = before[file].Split('\n').Zip(after[file].Split('\n')).Where(pair => pair.First != pair.Second);
        Assert.Equal("      \"price\": 40,", Assert.Single(changed).Second);

        await shell.OpenProjectAsync(Game, ct);
        SelectPotion(shell);
        Assert.Equal(40, Module(shell).ItemForm.Price);
        Assert.Equal([Path.GetFullPath(Game)], shell.RecentProjects);
    });

    [Fact]
    public Task An_unused_image_import_does_not_block_saving() => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        using var provider = Build(out var shell);
        await shell.NewProjectAsync(Game, ct);
        var tilesets = (TilesetEditorViewModel)shell.Modules.Single(static module => module.Id == "tilesets");
        Assert.NotNull(tilesets.Import("other.png", AssetImportTests.Png(32, 32)));

        SetPrice(shell, 40);
        await shell.SaveAsync(ct);

        Assert.Equal("Saved.", shell.StatusMessage);
        Assert.Contains("\"price\": 40", File.ReadAllText(PotionFile));
    });

    [Fact]
    public Task Text_split_over_files_is_saved_where_each_key_lives() => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        using var provider = Build(out var shell);
        await shell.NewProjectAsync(Game, ct);
        var first = Path.Combine(Game, "localization", "en.json");
        var second = Path.Combine(Game, "localization", "more.json");
        File.WriteAllText(second, "{\n  \"locale\": \"en\",\n  \"entries\": { \"a\": \"A\", \"b\": \"B\" }\n}\n");
        var untouched = File.ReadAllText(first);
        var folder = ProjectFolder.Open(Game);

        folder.Save(With(folder.Snapshot, "en", ("a", "changed"), ("b", null)));

        Assert.Equal(untouched, File.ReadAllText(first));
        var reopened = ProjectFolder.Open(Game).Snapshot.Localization;
        Assert.Equal("changed", reopened.Get(new LocalizationKey("a")));
        Assert.False(reopened.TryGet(new LocalizationKey("b"), out _));
    });

    [Fact]
    public Task A_new_locale_does_not_replace_a_file_of_another() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = Build(out var shell);
        await shell.NewProjectAsync(Game, TestContext.Current.CancellationToken);
        var taken = Path.Combine(Game, "localization", "fr.json");
        var german = "{ \"locale\": \"de\", \"entries\": { \"a\": \"A\" } }";
        File.WriteAllText(taken, german);
        var folder = ProjectFolder.Open(Game);

        folder.Save(With(folder.Snapshot, "fr", ("a", "Ah")));

        Assert.Equal(german, File.ReadAllText(taken));
        Assert.Equal("Ah", ProjectFolder.Open(Game).Snapshot.Localization.Get(new LocalizationKey("a"), "fr"));
    });

    private static ContentSnapshot With(ContentSnapshot snapshot, string locale, params (string Key, string? Text)[] changes)
    {
        var entries = snapshot.Localization.Locales.TryGetValue(locale, out var catalog)
            ? catalog.Entries
            : ImmutableDictionary<LocalizationKey, string>.Empty;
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
                snapshot.Localization.FallbackLocale));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_file_changed_outside_is_only_written_after_asking(bool confirm) => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        using var provider = Build(out var shell);
        await shell.NewProjectAsync(Game, ct);
        SetPrice(shell, 40);
        var outside = File.ReadAllText(PotionFile).Replace("\"maxStack\": 99", "\"maxStack\": 12");
        File.WriteAllText(PotionFile, outside);
        _dialogs.ConfirmResult = confirm;

        await shell.SaveAsync(ct);

        Assert.Contains("health-potion.json", Assert.Single(_dialogs.Confirmations).Message);
        Assert.Equal(
            confirm ? outside.Replace("\"price\": 25", "\"price\": 40") : outside,
            File.ReadAllText(PotionFile));
    });

    [Fact]
    public Task A_folder_with_files_is_not_overwritten_by_new() => AvaloniaTestHost.RunAsync(async () =>
    {
        Directory.CreateDirectory(Game);
        File.WriteAllText(Path.Combine(Game, "keep.txt"), "mine");
        using var provider = Build(out var shell);

        await shell.NewProjectAsync(Game, TestContext.Current.CancellationToken);

        Assert.Contains("not empty", Assert.Single(_dialogs.Errors).Message);
        Assert.False(shell.IsWorkspaceOpen);
        Assert.Single(Directory.EnumerateFileSystemEntries(Game));
    });

    [Fact]
    public Task The_open_project_renders() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = Build(out var shell);
        var window = provider.GetRequiredService<ShellWindow>();
        window.Width = 1440;
        window.Height = 900;
        window.Show();
        await shell.NewProjectAsync(Game, TestContext.Current.CancellationToken);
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
        Assert.True(Module(shell).Select(DocumentPath.Definition(
            new ContentId<ItemDefinition>(Guid.Parse("7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02")))));

    private static void SetPrice(ShellViewModel shell, int price)
    {
        SelectPotion(shell);
        Module(shell).ItemForm.Price = price;
        Module(shell).Save();
    }

    private SortedDictionary<string, string> Snapshot() => new(
        Directory.EnumerateFiles(Game, "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, File.ReadAllText),
        StringComparer.Ordinal);

    private ServiceProvider Build(out ShellViewModel shell)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new EditorShellOptions
        {
            ServiceAddress = "http://localhost:1",
            AuditIdentity = "test-editor",
            ValidationDebounce = TimeSpan.Zero,
            RecentProjectsFile = Path.Combine(_root, "recent.txt"),
        });
        services.AddSingleton<IContentServiceGateway>(new FakeContentServiceGateway());
        services.AddSingleton<IAssetPayloadStore, EditorAssetPayloadStore>();
        services.AddSingleton<IEditorWorkspaceSessionFactory, EditorWorkspaceSessionFactory>();
        services.AddSingleton<IEditorDialogs>(_dialogs);
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellWindow>();
        var provider = services.BuildServiceProvider();
        shell = provider.GetRequiredService<ShellViewModel>();
        return provider;
    }
}
