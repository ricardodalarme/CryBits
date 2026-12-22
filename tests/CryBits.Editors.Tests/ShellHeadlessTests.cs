using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.VisualTree;
using CryBits.Editors.Composition;
using CryBits.Editors.Modules.Definitions;
using CryBits.Editors.Modules.Localization;
using CryBits.Editors.Services;
using CryBits.Editors.ViewModels;
using CryBits.Editors.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The headless shell: every module loads, binds, and renders without a missing resource.
/// </summary>
public sealed class ShellHeadlessTests
{
    [Fact]
    public Task Shell_LoadsEveryModuleAndRenders() => AvaloniaTestHost.Run(() =>
    {
        using var provider = BuildProvider(out var shell);
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        AvaloniaTestHost.Pump();

        Assert.Equal(7, shell.Modules.Count);
        foreach (var module in shell.Modules)
        {
            shell.SelectedModule = module;
            AvaloniaTestHost.Pump();

            var host = FindModuleHost(window);
            Assert.NotNull(host);
            host!.UpdateLayout();
            Assert.NotNull(host.Presenter?.Child);
        }

        _ = window.CaptureRenderedFrame();
        window.Close();
        AvaloniaTestHost.Pump();
    });

    [Fact]
    public Task Shell_ResolvesEveryModuleView() => AvaloniaTestHost.Run(() =>
    {
        using var provider = BuildProvider(out var shell);
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        AvaloniaTestHost.Pump();

        shell.SelectedModule = shell.Modules.Single(static module => module.Id == "maps");
        AvaloniaTestHost.Pump();
        Assert.IsType<MapModuleView>(FindModuleHost(window)!.Presenter?.Child);

        shell.SelectedModule = shell.Modules.Single(static module => module.Id == "definitions");
        AvaloniaTestHost.Pump();
        Assert.IsType<DefinitionModuleView>(FindModuleHost(window)!.Presenter?.Child);

        shell.SelectedModule = shell.Modules.Single(static module => module.Id == "tilesets");
        AvaloniaTestHost.Pump();
        Assert.IsType<TilesetModuleView>(FindModuleHost(window)!.Presenter?.Child);

        shell.SelectedModule = shell.Modules.Single(static module => module.Id == "localization");
        AvaloniaTestHost.Pump();
        Assert.IsType<LocalizationModuleView>(FindModuleHost(window)!.Presenter?.Child);

        shell.SelectedModule = shell.Modules.Single(static module => module.Id == "validation");
        AvaloniaTestHost.Pump();
        Assert.IsType<ValidationModuleView>(FindModuleHost(window)!.Presenter?.Child);

        shell.SelectedModule = shell.Modules.Single(static module => module.Id == "publish");
        AvaloniaTestHost.Pump();
        Assert.IsType<PublishModuleView>(FindModuleHost(window)!.Presenter?.Child);

        window.Close();
        AvaloniaTestHost.Pump();
    });

    [Fact]
    public Task LocalizationModule_KeepsTheChosenLocaleWhileEditingInTheWindow() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = BuildProvider(out var shell);
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        shell.SelectedModule = shell.Modules.Single(static module => module.Id == "localization");
        AvaloniaTestHost.Pump();
        var module = Assert.IsType<LocalizationEditorViewModel>(shell.SelectedModule);
        module.NewKey = "greeting";
        module.NewValue = "Hello";
        module.AddEntry();
        module.NewLocaleCode = "pt-BR";
        module.AddLocale();
        AvaloniaTestHost.Pump();

        var view = Assert.IsType<LocalizationModuleView>(FindModuleHost(window)!.Presenter?.Child);
        var locales = view.GetVisualDescendants().OfType<ListBox>().First();
        locales.SelectedItem = "en";
        AvaloniaTestHost.Pump();
        locales.SelectedItem = "pt-BR";
        AvaloniaTestHost.Pump();
        Assert.Equal("pt-BR", module.SelectedLocale);

        module.EntryValue = "Ola";
        module.SaveEntry();
        AvaloniaTestHost.Pump();

        Assert.Equal("pt-BR", module.SelectedLocale);
        Assert.Equal("pt-BR", locales.SelectedItem);
        Assert.Equal("greeting", module.SelectedEntry?.KeyText);
        Assert.Equal("Ola", module.EntryValue);

        window.Close();
        AvaloniaTestHost.Pump();
    });

    [Fact]
    public Task Shell_RendersAnOpenedWorkspaceAndDiagnosticsPanel() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = BuildProvider(out var shell);
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        AvaloniaTestHost.Pump();

        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken).ConfigureAwait(true);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());
        AvaloniaTestHost.Pump();

        Assert.True(shell.IsWorkspaceOpen);
        Assert.True(shell.IsDirty);
        Assert.Single(shell.DiffChanges);
        _ = window.CaptureRenderedFrame();

        window.Close();
        AvaloniaTestHost.Pump();
    });

    [Fact]
    public Task Shell_ProducesNoBindingOrResourceErrors() => AvaloniaTestHost.Run(() =>
    {
        AvaloniaTestHost.Pump();
        ILogSink? previous = Logger.Sink;
        var collector = new BindingResourceCollector();
        Logger.Sink = collector;

        try
        {
            using var provider = BuildProvider(out var shell);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            AvaloniaTestHost.Pump();

            foreach (var module in shell.Modules)
            {
                shell.SelectedModule = module;
                AvaloniaTestHost.Pump();
            }

            _ = window.CaptureRenderedFrame();
            window.Close();
            AvaloniaTestHost.Pump();
        }
        finally
        {
            Logger.Sink = previous;
        }

        Assert.True(
            collector.Messages.Count == 0,
            string.Join(Environment.NewLine, collector.Messages));
    });

    [Fact]
    public Task EditorComposition_ResolvesTheShellAndWindow() => AvaloniaTestHost.Run(() =>
    {
        using var provider = EditorComposition.Build(EditorTestData.Options());
        var window = provider.GetRequiredService<ShellWindow>();

        Assert.NotNull(window.DataContext);
        Assert.IsType<ShellViewModel>(window.DataContext);
    });

    private static ServiceProvider BuildProvider(
        out ShellViewModel shell,
        CryBits.Content.Catalogs.ContentSnapshot? baseSnapshot = null)
    {
        var gateway = new FakeContentServiceGateway
        {
            BaseSnapshot = baseSnapshot ?? EditorTestData.EmptyBase(),
        };
        var payloads = new EditorAssetPayloadStore();
        var services = new ServiceCollection();
        services.AddSingleton(EditorTestData.Options());
        services.AddSingleton<IContentServiceGateway>(gateway);
        services.AddSingleton<IAssetPayloadStore>(payloads);
        services.AddSingleton<IEditorWorkspaceSessionFactory>(new FakeEditorSessionFactory(gateway, payloads));
        services.AddSingleton<IEditorDialogs, FakeEditorDialogs>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellWindow>();
        var provider = services.BuildServiceProvider();
        shell = provider.GetRequiredService<ShellViewModel>();
        return provider;
    }

    [Fact]
    public Task DefinitionModule_TabIndexShowsTheMatchingForm() => AvaloniaTestHost.RunAsync(async () =>
    {
        using var provider = BuildProvider(out var shell, EditorTestData.DefinitionBase());
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        AvaloniaTestHost.Pump();
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        shell.SelectedModule = shell.Modules.Single(static module => module.Id == "definitions");
        AvaloniaTestHost.Pump();

        var view = Assert.IsType<DefinitionModuleView>(FindModuleHost(window)!.Presenter?.Child);
        var tabs = view.GetVisualDescendants().OfType<TabControl>().First();
        Assert.Equal(
            ["Classes", "Items", "NPCs"],
            tabs.Items.OfType<TabItem>().Select(static tab => tab.Header?.ToString()).ToArray());

        var module = Assert.IsType<DefinitionEditorViewModel>(
            shell.Modules.Single(static candidate => candidate.Id == "definitions"));
        (int Index, DefinitionEditorKind Kind, Guid ExpectedId)[] expectations =
        [
            (0, DefinitionEditorKind.Class, EditorTestData.ClassId.Value),
            (1, DefinitionEditorKind.Item, EditorTestData.ItemId.Value),
            (2, DefinitionEditorKind.Npc, EditorTestData.NpcId.Value),
        ];

        foreach (var (index, kind, expectedId) in expectations)
        {
            tabs.SelectedIndex = index;
            AvaloniaTestHost.Pump();

            Assert.Equal(index, module.SelectedKindIndex);
            Assert.Equal(kind, module.SelectedKind);
            Assert.True(
                kind switch
                {
                    DefinitionEditorKind.Class => module.IsClassKind && module.ClassForm.Id.Value == expectedId,
                    DefinitionEditorKind.Item => module.IsItemKind && module.ItemForm.Id.Value == expectedId,
                    _ => module.IsNpcKind && module.NpcForm.Id.Value == expectedId,
                },
                FormattableString.Invariant(
                    $"tab {index} selected kind {module.SelectedKind}; class {module.ClassForm.Id.Value:D}; item {module.ItemForm.Id.Value:D}; npc {module.NpcForm.Id.Value:D}; expected {expectedId:D}"));
        }

        Assert.True(tabs.IsVisible);
        window.Close();
        AvaloniaTestHost.Pump();
    });

    private static ContentControl? FindModuleHost(Window window) =>
        window.FindControl<ContentControl>("ModuleHost");

    private sealed class BindingResourceCollector : ILogSink
    {
        public List<string> Messages { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) =>
            level >= LogEventLevel.Warning &&
            (area.Contains("Binding", StringComparison.OrdinalIgnoreCase) ||
             area.Contains("Resource", StringComparison.OrdinalIgnoreCase) ||
             area.Contains("Markup", StringComparison.OrdinalIgnoreCase));

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Record(level, area, messageTemplate, []);

        public void Log(
            LogEventLevel level,
            string area,
            object? source,
            string messageTemplate,
            params object?[] propertyValues) =>
            Record(level, area, messageTemplate, propertyValues);

        private void Record(LogEventLevel level, string area, string template, object?[] values)
        {
            if (IsEnabled(level, area))
            {
                Messages.Add(FormattableString.Invariant($"{level} {area}: {template} [{string.Join(", ", values)}]"));
            }
        }
    }
}
