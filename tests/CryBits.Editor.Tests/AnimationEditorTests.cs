using Avalonia.Headless;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using AssetUse = CryBits.Content.Pipeline.Folders.AssetUse;
using ProjectFolder = CryBits.Editor.Folders.ProjectFolder;

namespace CryBits.Editor.Tests;

/// <summary>Cutting a sheet into a walking character without writing rectangles.</summary>
public sealed class AnimationEditorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("crybits-animations-").FullName;
    private readonly FakeEditorDialogs _dialogs = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public Task An_imported_rpg_maker_sheet_walks_without_any_editing() => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        var game = Path.Combine(_root, "game");
        using var provider = Build(out var shell);
        await shell.NewProjectAsync(game, ct);

        await shell.ImportAssetAsync(Picture("$hero.png", 96, 128), AssetUse.Character);
        await shell.ImportAssetAsync(Picture("xp.png", 128, 192), AssetUse.Character);

        Assert.Empty(_dialogs.Errors);
        var assets = ProjectFolder.Open(game).Snapshot.Assets.Items.Where(asset => asset.Kind == AssetKind.SpriteSheet).ToArray();
        Assert.Equal(2, assets.Length);
        Assert.All(assets, asset => Assert.True(asset.SpriteSheet!.TryGetAnimation("walk", out _)));
        Assert.All(assets, asset => Assert.NotEqual(0, asset.PivotY));
    });

    [Fact]
    public Task Looking_changes_nothing_and_a_cut_can_be_undone_saved_and_read_again() => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterGameCopy.Create();
        var manifest = Path.Combine(game, "assets.json");
        using var provider = Build(out var shell);
        await shell.OpenProjectAsync(game, ct);
        var module = shell.Modules.OfType<AnimationsViewModel>().Single();
        var written = File.ReadAllText(manifest);

        module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
        module.Pattern = module.Patterns.Single(pattern => pattern.Kind == SheetPatternKind.RpgMakerSingle);
        module.SelectedClip = "idle";
        module.Advance();
        module.StepCommand.Execute(null);

        Assert.False(shell.IsDirty);
        var before = module.Shown!;

        module.CutCommand.Execute(null);

        Assert.True(shell.IsDirty);
        Assert.Contains("walk (4)", module.Summary, StringComparison.Ordinal);
        shell.UndoCommand.Execute(null);
        Assert.False(shell.IsDirty);
        Assert.Equal(before.Frames, module.Shown!.Frames);
        shell.RedoCommand.Execute(null);
        var cut = module.Shown!;

        await shell.SaveAsync(ct);

        Assert.Equal("Saved.", shell.StatusMessage);
        Assert.NotEqual(written, File.ReadAllText(manifest));
        var saved = ProjectFolder.Open(game).Snapshot.Assets.Get(cut.Id);
        Assert.Equal(cut.Frames, saved.Frames);
        Assert.Equal((cut.PivotX, cut.PivotY), (saved.PivotX, saved.PivotY));
        // The knight keeps its attack, which the cut does not make.
        Assert.Equal(
            before.SpriteSheet!.Animations.Select(clip => clip.Name).Order(),
            saved.SpriteSheet!.Animations.Select(clip => clip.Name).Order());
        Directory.Delete(game, recursive: true);
    });

    [Fact]
    public Task The_screen_shows_the_sheet_and_every_direction() => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterGameCopy.Create();
        using var provider = Build(out var shell);
        await shell.OpenProjectAsync(game, ct);
        var module = shell.Modules.OfType<AnimationsViewModel>().Single();
        shell.SelectedModule = module;
        module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");

        var window = new ShellWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        AvaloniaTestHost.Pump();
        using var frame = window.CaptureRenderedFrame();
        if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
        {
            frame!.Save(Path.Combine(folder, "animations.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        Assert.NotNull(frame);
        window.Close();
        Directory.Delete(game, recursive: true);
    });

    private string Picture(string name, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private ServiceProvider Build(out ShellViewModel shell)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new EditorShellOptions
        {
            ValidationDebounce = TimeSpan.Zero,
            RecentProjectsFile = Path.Combine(_root, "recent.txt"),
        });
        services.AddSingleton<IEditorDialogs>(_dialogs);
        services.AddSingleton<ShellViewModel>();
        var provider = services.BuildServiceProvider();
        shell = provider.GetRequiredService<ShellViewModel>();
        return provider;
    }
}
