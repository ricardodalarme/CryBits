using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;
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
                Path.Combine(source, "src", "CryBits.Editor", "Panels"),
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
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var shell = await editor.ShowAsync(EditorTestData.Folder(), session, ct);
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
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            AvaloniaTestHost.Pump();
            var shell = await editor.ShowAsync(EditorTestData.Folder(), session, ct);
            window.Width = width;
            window.Height = height;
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
            using var module = new DefinitionEditorViewModel(session);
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

            var titles = DefinitionScreen.Kinds(module);
            Assert.Equal(27, titles.Count);
            var tree = DefinitionScreen.Named<ItemsControl>(view, "Definition kinds");
            var shown = tree.GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(static block => block.IsEffectivelyVisible)
                .Select(DisplayText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.All(titles, title => Assert.Contains(title, shown));

            var grid = DefinitionScreen.Named<ItemsControl>(view, "Definition form");

            string[] longLabels = ["Changes look when equipped", "Equipment bonuses", "Potion experience"];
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
