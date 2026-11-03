using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using CryBits.Editors.Composition;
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

        Assert.Equal(8, shell.Modules.Count);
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
    public Task Shell_ResolvesPlaceholderValidationAndPublishViews() => AvaloniaTestHost.Run(() =>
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

    private static ServiceProvider BuildProvider(out ShellViewModel shell)
    {
        var gateway = new FakeContentServiceGateway();
        var services = new ServiceCollection();
        services.AddSingleton(EditorTestData.Options());
        services.AddSingleton<IContentServiceGateway>(gateway);
        services.AddSingleton<IEditorWorkspaceSessionFactory>(new FakeEditorSessionFactory(gateway));
        services.AddSingleton<IEditorDialogs, FakeEditorDialogs>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellWindow>();
        var provider = services.BuildServiceProvider();
        shell = provider.GetRequiredService<ShellViewModel>();
        return provider;
    }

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
