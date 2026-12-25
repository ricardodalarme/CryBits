using Avalonia.Headless;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Effects;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using CryBits.Rendering.DrawLists;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>The live preview beside the effect form. Time is stepped by hand.</summary>
public sealed class EffectPreviewTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();
    private readonly string _recent = Path.Combine(Path.GetTempPath(), $"crybits-effects-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        Directory.Delete(_game, recursive: true);
        File.Delete(_recent);
    }

    [Fact]
    public Task Looking_at_effects_plays_them_and_changes_nothing() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = Build(out var shell);
        var module = await OpenEffects(shell);
        var preview = module.EffectPreview;

        foreach (var entry in module.Definitions.ToArray())
        {
            module.SelectedDefinition = entry;
            preview.Advance(0.02);
            preview.Advance(0.1);
            var frame = preview.BuildFrame(380, 300);
            Assert.NotNull(frame);
            Assert.NotEmpty(frame.DrawList.Commands.OfType<DrawSprite>());
            Assert.NotEmpty(preview.Parts);
            Assert.NotEmpty(preview.UsedBy);
        }

        Assert.False(shell.IsDirty);
    });

    [Fact]
    public Task A_change_shows_at_once_from_the_start_and_is_drawn_the_same_every_time() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = Build(out var shell);
        var module = await OpenEffects(shell);
        var preview = module.EffectPreview;
        module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Fire burst");
        preview.Advance(0);
        preview.Advance(0.1);
        Assert.Contains("Spell: ", string.Join('\n', preview.UsedBy), StringComparison.Ordinal);
        var before = preview.BuildFrame(380, 300)!.DrawList.Commands.ToArray();
        Assert.Equal(before, preview.BuildFrame(380, 300)!.DrawList.Commands.ToArray());

        module.VisualEffectForm.SetValue("LightRadius", 9);
        preview.Advance(0.1);

        Assert.Equal(0, preview.Time);
        preview.BackgroundIndex = (int)EffectBackground.Night;
        preview.Time = 100;
        Assert.False(preview.IsPlaying);
        Assert.NotEqual(before.Length, preview.BuildFrame(380, 300)!.DrawList.Commands.Count());
    });

    [Fact]
    public Task It_repeats_or_stops_at_the_end() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = Build(out var shell);
        var preview = (await OpenEffects(shell)).EffectPreview;
        preview.Advance(0);

        preview.Advance((preview.Length + 100) / 1000d);
        Assert.True(preview.IsPlaying);
        preview.Advance(5);
        Assert.Equal(0, preview.Time);

        preview.Repeat = false;
        preview.Advance(20);
        Assert.False(preview.IsPlaying);
        Assert.Equal(preview.Length, preview.Time);
        preview.PlayPauseCommand.Execute(null);
        Assert.True(preview.IsPlaying);
        Assert.Equal(0, preview.Time);
    });

    [Fact]
    public Task The_screen_shows_the_form_and_the_preview() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = Build(out var shell);
        var module = await OpenEffects(shell);
        module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Level up");
        var window = new ShellWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        module.EffectPreview.Advance(0);
        module.EffectPreview.Time = 350;
        AvaloniaTestHost.Pump();

        using var frame = window.CaptureRenderedFrame();
        if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
        {
            frame!.Save(Path.Combine(folder, "effects.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        Assert.NotNull(frame);
        window.Close();
    });

    private async Task<DefinitionEditorViewModel> OpenEffects(ShellViewModel shell)
    {
        await shell.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
        var module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
        shell.SelectedModule = module;
        module.SelectedKind = DefinitionEditorKind.VisualEffect;
        return module;
    }

    private ServiceProvider Build(out ShellViewModel shell)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new EditorShellOptions
        {
            ValidationDebounce = TimeSpan.Zero,
            RecentProjectsFile = _recent,
        });
        services.AddSingleton<IEditorDialogs>(new FakeEditorDialogs());
        services.AddSingleton<ShellViewModel>();
        var provider = services.BuildServiceProvider();
        shell = provider.GetRequiredService<ShellViewModel>();
        return provider;
    }
}
