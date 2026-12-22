using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.VisualTree;
using CryBits.Editor.Composition;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using Microsoft.Extensions.DependencyInjection;
using System.Text.RegularExpressions;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>
/// The Nox theme: resources, no hand-written view colours, and dropdowns in a headless session.
/// </summary>
public sealed partial class NoxThemeTests
{
    [Fact]
    public void Views_UseNoxResourcesInsteadOfWrittenColours()
    {
        var source = RepositoryRoot();
        var app = File.ReadAllText(Path.Combine(source, "src", "CryBits.Editor", "App.axaml"));
        Assert.Contains("<nox:NoxTheme />", app, StringComparison.Ordinal);
        Assert.Contains("<noxpg:NoxPropertyGridTheme />", app, StringComparison.Ordinal);
        Assert.DoesNotContain("FluentTheme", app, StringComparison.Ordinal);

        var views = Directory.EnumerateFiles(
                Path.Combine(source, "src", "CryBits.Editor", "Views"),
                "*.axaml",
                SearchOption.AllDirectories)
            .ToArray();
        Assert.NotEmpty(views);

        foreach (var view in views)
        {
            var text = File.ReadAllText(view);
            Assert.False(
                HexColour().IsMatch(text),
                FormattableString.Invariant($"{Path.GetFileName(view)} writes a colour directly; use a Nox resource."));
        }
    }

    [Fact]
    public Task EveryVisibleDropdown_OpensInAHeadlessSession() => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        var baseSnapshot = EditorTestData.MapBase();
        using var session = new EditorWorkspaceSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
        using var provider = EditorComposition.Build(EditorTestData.Options());
        var shell = provider.GetRequiredService<ShellViewModel>();
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        await shell.ShowAsync(session, "theme test", ct);
        AvaloniaTestHost.Pump();

        var opened = 0;
        foreach (var module in shell.Modules)
        {
            shell.SelectedModule = module;
            AvaloniaTestHost.Pump();
            foreach (var combo in window.GetVisualDescendants().OfType<ComboBox>().Where(static box => box.IsEffectivelyVisible))
            {
                combo.IsDropDownOpen = true;
                AvaloniaTestHost.Pump();
                Assert.True(combo.IsDropDownOpen, FormattableString.Invariant($"{module.Id}: a dropdown did not open."));
                combo.IsDropDownOpen = false;
                AvaloniaTestHost.Pump();
                opened++;
            }
        }

        Assert.True(opened > 0, "No visible dropdown was found in the shell.");
        window.Close();
        AvaloniaTestHost.Pump();
    });


    [Theory]
    [InlineData(1440, 900)]
    [InlineData(1920, 1080)]
    public Task EveryModule_RendersAtTheTargetSizeWithoutBindingErrors(int width, int height) => AvaloniaTestHost.RunAsync(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        var baseSnapshot = EditorTestData.MapBase();
        using var session = new EditorWorkspaceSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
        using var provider = EditorComposition.Build(EditorTestData.Options());
        var shell = provider.GetRequiredService<ShellViewModel>();
        var window = provider.GetRequiredService<ShellWindow>();
        window.Width = width;
        window.Height = height;
        window.Show();
        await shell.ShowAsync(session, "theme test", ct);
        AvaloniaTestHost.Pump();

        Logger.Sink = new Collector();
        try
        {
            foreach (var module in shell.Modules)
            {
                shell.SelectedModule = module;
                AvaloniaTestHost.Pump();
                Assert.True(window.ClientSize.Width <= width + 1);
                Assert.True(window.ClientSize.Height <= height + 1);
                _ = window.CaptureRenderedFrame();
            }
        }
        finally
        {
            var collector = (Collector)Logger.Sink!;
            Logger.Sink = null;
            Assert.True(collector.Messages.Count == 0, string.Join(Environment.NewLine, collector.Messages));
        }

        window.Close();
        AvaloniaTestHost.Pump();
    });

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (Directory.Exists(Path.Combine(folder.FullName, "src", "CryBits.Editor")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository root was not found above the test output.");
    }

    [GeneratedRegex("#[0-9A-Fa-f]{3,8}\\b", RegexOptions.CultureInvariant)]
    private static partial Regex HexColour();

    private sealed class Collector : ILogSink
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
