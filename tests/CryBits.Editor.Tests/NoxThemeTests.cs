using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Composition;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using Microsoft.Extensions.DependencyInjection;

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

        var views = Directory
            .EnumerateFiles(
                Path.Combine(source, "src", "CryBits.Editor", "Views"),
                "*.axaml",
                SearchOption.AllDirectories
            )
            .ToArray();
        Assert.NotEmpty(views);

        foreach (var view in views)
        {
            var text = File.ReadAllText(view);
            Assert.False(
                HexColour().IsMatch(text),
                FormattableString.Invariant($"{Path.GetFileName(view)} writes a colour directly; use a Nox resource.")
            );
        }
    }

    [Fact]
    public Task EveryVisibleDropdown_OpensInAHeadlessSession() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var baseSnapshot = EditorTestData.MapBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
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
                foreach (
                    var combo in window
                        .GetVisualDescendants()
                        .OfType<ComboBox>()
                        .Where(static box => box.IsEffectivelyVisible)
                )
                {
                    combo.IsDropDownOpen = true;
                    AvaloniaTestHost.Pump();
                    Assert.True(
                        combo.IsDropDownOpen,
                        FormattableString.Invariant($"{module.Id}: a dropdown did not open.")
                    );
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
    public Task EveryModule_RendersAtTheTargetSizeWithoutBindingErrors(int width, int height) =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var baseSnapshot = EditorTestData.DefinitionBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
            using var provider = EditorComposition.Build(EditorTestData.Options());
            var shell = provider.GetRequiredService<ShellViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Width = width;
            window.Height = height;
            window.Show();
            AvaloniaTestHost.Pump();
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
                    var frame = window.CaptureRenderedFrame();
                    if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { Length: > 0 } folder)
                    {
                        Directory.CreateDirectory(folder);
                        frame?.Save(
                            Path.Combine(folder, FormattableString.Invariant($"{module.Id}-{width}x{height}.png")),
                            new Avalonia.Media.Imaging.PngBitmapEncoderOptions()
                        );
                    }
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

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(1920, 1080)]
    public Task DefinitionModule_ShowsEveryKindAndFullPropertyLabels(int width, int height) =>
        AvaloniaTestHost.Run(() =>
        {
            var baseSnapshot = EditorTestData.DefinitionBase();
            using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
            using var module = new DefinitionEditorViewModel();
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<ItemDefinition>();
            var view = new DefinitionModuleView { DataContext = module };
            var window = new Window
            {
                Content = view,
                Width = width,
                Height = height,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            var tabs = view.GetVisualDescendants()
                .OfType<TabControl>()
                .Single(control =>
                    string.Equals(
                        Avalonia.Automation.AutomationProperties.GetName(control),
                        "Definition kinds",
                        StringComparison.Ordinal
                    )
                );
            Assert.Equal(30, tabs.ItemCount);
            string[] headers =
            [
                .. tabs.Items.OfType<TabItem>().Select(static tab => tab.Header?.ToString() ?? string.Empty),
            ];
            Assert.Equal(["Staff roles", "Events"], headers[^2..]);
            var tabsOrigin = tabs.TranslatePoint(default, view)!.Value;
            foreach (var tab in tabs.Items.OfType<TabItem>())
            {
                Assert.True(tab.IsEffectivelyVisible, FormattableString.Invariant($"The {tab.Header} tab is hidden."));
                Assert.True(
                    tab.Bounds.Width > 0 && tab.Bounds.Height > 0,
                    FormattableString.Invariant($"The {tab.Header} tab has no size.")
                );
                var origin = tab.TranslatePoint(default, view)!.Value;
                Assert.True(
                    origin.X >= tabsOrigin.X - 0.5,
                    FormattableString.Invariant($"The {tab.Header} tab starts off the left edge at {origin.X}.")
                );
                Assert.True(
                    origin.Y >= tabsOrigin.Y - 0.5,
                    FormattableString.Invariant($"The {tab.Header} tab starts above the top edge at {origin.Y}.")
                );
                Assert.True(
                    origin.X + tab.Bounds.Width <= tabsOrigin.X + tabs.Bounds.Width + 0.5,
                    FormattableString.Invariant(
                        $"The {tab.Header} tab is cut off on the right: ends at {origin.X + tab.Bounds.Width}, the tab strip ends at {tabsOrigin.X + tabs.Bounds.Width}."
                    )
                );
                Assert.True(
                    origin.Y + tab.Bounds.Height <= tabsOrigin.Y + tabs.Bounds.Height + 0.5,
                    FormattableString.Invariant(
                        $"The {tab.Header} tab is cut off at the bottom: ends at {origin.Y + tab.Bounds.Height}, the tab strip ends at {tabsOrigin.Y + tabs.Bounds.Height}."
                    )
                );
                var header = tab.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .First(block =>
                        string.Equals(DisplayText(block), tab.Header?.ToString(), StringComparison.Ordinal)
                    );
                Assert.True(
                    header.Bounds.Width + 0.5 >= header.DesiredSize.Width,
                    FormattableString.Invariant($"The {tab.Header} tab header text is clipped.")
                );
            }

            var grid = view.GetVisualDescendants()
                .OfType<Avalonia.PropertyGrid.Controls.PropertyGrid>()
                .Single(control =>
                    string.Equals(
                        Avalonia.Automation.AutomationProperties.GetName(control),
                        "Definition form",
                        StringComparison.Ordinal
                    )
                );

            string[] longLabels = ["Changes look when equipped", "Attribute bonuses", "Potion experience"];
            foreach (var label in longLabels)
            {
                var block = grid.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .FirstOrDefault(candidate =>
                        string.Equals(DisplayText(candidate), label, StringComparison.Ordinal)
                    );
                Assert.True(block is not null, FormattableString.Invariant($"The '{label}' label was not found."));
                Assert.True(
                    block!.IsEffectivelyVisible,
                    FormattableString.Invariant($"The '{label}' label is hidden.")
                );
                var probe = new TextBlock
                {
                    Text = label,
                    FontFamily = block.FontFamily,
                    FontSize = block.FontSize,
                    FontWeight = block.FontWeight,
                    FontStyle = block.FontStyle,
                };
                probe.Measure(Size.Infinity);
                Assert.True(
                    block.Bounds.Width + 0.5 >= probe.DesiredSize.Width,
                    FormattableString.Invariant(
                        $"The '{label}' label is clipped: {block.Bounds.Width} wide, needs {probe.DesiredSize.Width}."
                    )
                );
                var origin = block.TranslatePoint(default, view)!.Value;
                Assert.True(
                    origin.X + block.Bounds.Width <= view.Bounds.Width + 0.5,
                    FormattableString.Invariant($"The '{label}' label is off the right edge.")
                );
            }

            window.Close();
            AvaloniaTestHost.Pump();
        });

    private static string DisplayText(TextBlock block) =>
        !string.IsNullOrEmpty(block.Text)
            ? block.Text
            : string.Concat(
                block.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(static run => run.Text) ?? []
            );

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
            level >= LogEventLevel.Warning
            && (
                area.Contains("Binding", StringComparison.OrdinalIgnoreCase)
                || area.Contains("Resource", StringComparison.OrdinalIgnoreCase)
                || area.Contains("Markup", StringComparison.OrdinalIgnoreCase)
            );

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Record(level, area, messageTemplate, []);

        public void Log(
            LogEventLevel level,
            string area,
            object? source,
            string messageTemplate,
            params object?[] propertyValues
        ) => Record(level, area, messageTemplate, propertyValues);

        private void Record(LogEventLevel level, string area, string template, object?[] values)
        {
            if (IsEnabled(level, area))
            {
                Messages.Add(FormattableString.Invariant($"{level} {area}: {template} [{string.Join(", ", values)}]"));
            }
        }
    }
}
