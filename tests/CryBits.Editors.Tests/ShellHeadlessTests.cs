using Avalonia.Controls;
using Avalonia.Headless;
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
        Assert.IsType<PlaceholderModuleView>(FindModuleHost(window)!.Presenter?.Child);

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
        await shell.ValidateAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        AvaloniaTestHost.Pump();

        Assert.True(shell.IsWorkspaceOpen);
        Assert.Single(shell.DiffChanges);
        _ = window.CaptureRenderedFrame();

        window.Close();
        AvaloniaTestHost.Pump();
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
}
