using System.Text.Json.Nodes;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Adding, removing and choosing languages, saved to the game folder.</summary>
public sealed class LanguageManagementTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task An_added_language_is_saved_before_any_translation_and_can_become_the_fallback_or_be_removed() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var dialogs = new FakeEditorDialogs();
            var file = Path.Combine(_game, "localization", "fr.json");
            using var provider = Build(dialogs, out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;

            module.Locales.NewCode = "fr";
            module.Locales.Add();

            Assert.True(shell.Checking.IsDirty);
            await shell.Projects.SaveCommand.ExecuteAsync();
            Assert.True(File.Exists(file), module.Status);

            using var reopened = Build(dialogs, out var again);
            module = await Open(again);
            var second = again.Workspace!;
            Assert.Contains("fr", module.Locales.Codes);
            module.SelectedLocale = "fr";
            module.MakeFallbackCommand.Execute(null);
            Assert.Equal("fr", module.Locales.Fallback);
            Assert.False(module.RemoveLocaleCommand.CanExecute(null));
            module.SelectedLocale = "en";
            module.MakeFallbackCommand.Execute(null);
            module.SelectedLocale = "fr";
            dialogs.ConfirmResult = false;
            await module.RemoveLocaleCommand.ExecuteAsync();
            Assert.Contains("fr", module.Locales.Codes);
            dialogs.ConfirmResult = true;
            await module.RemoveLocaleCommand.ExecuteAsync();

            Assert.DoesNotContain("fr", module.Locales.Codes);
            Assert.Equal("en", module.SelectedLocale);
            await second.Projects.SaveCommand.ExecuteAsync();
            Assert.False(File.Exists(file), module.Status);
        });

    [Fact]
    public Task The_fallback_language_is_saved_with_the_rules() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(new FakeEditorDialogs(), out var editor);
            var module = await Open(editor);
            var shell = editor.Workspace!;
            var other = module.Locales.Codes.First(code => code != module.Locales.Fallback);

            module.SelectedLocale = other;
            module.MakeFallbackCommand.Execute(null);
            await shell.Projects.SaveCommand.ExecuteAsync();

            var rules = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(_game, "rules.json")))!;
            Assert.Equal(other, (string?)rules["fallbackLocale"]);
        });

    private static ServiceProvider Build(FakeEditorDialogs dialogs, out EditorViewModel editor)
    {
        var services = new ServiceCollection();
        services.AddSingleton(EditorTestData.Options());
        services.AddSingleton<IEditorDialogs>(dialogs);
        services.AddSingleton<EditorViewModel>();
        var provider = services.BuildServiceProvider();
        editor = provider.GetRequiredService<EditorViewModel>();
        return provider;
    }

    private async Task<LocalizationEditorViewModel> Open(EditorViewModel editor)
    {
        await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
        var shell = editor.Workspace!;
        var module = shell.Modules.OfType<LocalizationEditorViewModel>().Single();
        shell.SelectedModule = module;
        return module;
    }
}
