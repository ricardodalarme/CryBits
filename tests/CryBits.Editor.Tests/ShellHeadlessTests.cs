using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Panels.Assets;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Panels.Validation;
using CryBits.Editor.Ui.Dialogs;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>
/// The headless shell: every module loads, binds, and renders without a missing resource.
/// </summary>
public sealed class ShellHeadlessTests
{
    [Fact]
    public Task Shell_LoadsEveryModuleAndRenders() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = BuildProvider(out var editor);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var shell = await editor.ShowAsync(EditorTestData.Folder(), Session(EditorTestData.EmptyBase()));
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
    public Task Shell_ResolvesEveryModuleView() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = BuildProvider(out var editor);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var shell = await editor.ShowAsync(EditorTestData.Folder(), Session(EditorTestData.EmptyBase()));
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

            shell.SelectedModule = shell.Modules.Single(static module => module.Id == "assets");
            AvaloniaTestHost.Pump();
            Assert.IsType<AssetsModuleView>(FindModuleHost(window)!.Presenter?.Child);

            shell.SelectedModule = shell.Modules.Single(static module => module.Id == "animations");
            AvaloniaTestHost.Pump();
            Assert.IsType<AnimationsModuleView>(FindModuleHost(window)!.Presenter?.Child);

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task List_modules_use_named_icon_actions() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = BuildProvider(out var editor);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var shell = await editor.ShowAsync(EditorTestData.Folder(), Session(EditorTestData.EmptyBase()));

            var tilesets = Assert.IsType<TilesetEditorViewModel>(
                shell.Modules.Single(static module => module.Id == "tilesets")
            );
            shell.SelectedModule = tilesets;
            AvaloniaTestHost.Pump();
            AssertIconAction(window, "Add tileset", tilesets.Creator.NewTilesetCommand);
            AssertIconAction(window, "Remove tileset", tilesets.DeleteTilesetCommand);

            var localization = Assert.IsType<LocalizationEditorViewModel>(
                shell.Modules.Single(static module => module.Id == "localization")
            );
            shell.SelectedModule = localization;
            AvaloniaTestHost.Pump();
            AssertIconAction(window, "Add locale", localization.Locales.AddCommand);
            AssertIconAction(window, "Remove selected language", localization.RemoveLocaleCommand);
            AssertIconAction(window, "Add key", localization.AddEntryCommand);

            var animations = Assert.IsType<AnimationsViewModel>(
                shell.Modules.Single(static module => module.Id == "animations")
            );
            shell.SelectedModule = animations;
            AvaloniaTestHost.Pump();
            AssertIconAction(window, "Add animation", animations.ClipList.AddClipCommand);
            AssertIconAction(window, "Delete animation", animations.ClipList.DeleteClipCommand);

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task LocalizationModule_KeepsTheChosenLocaleWhileEditingInTheWindow() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = BuildProvider(out var editor);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var shell = await editor.ShowAsync(
                EditorTestData.Folder(),
                Session(EditorTestData.EmptyBase()),
                TestContext.Current.CancellationToken
            );
            shell.SelectedModule = shell.Modules.Single(static module => module.Id == "localization");
            AvaloniaTestHost.Pump();
            var module = Assert.IsType<LocalizationEditorViewModel>(shell.SelectedModule);
            module.AddEntry("greeting", "Hello");
            module.Locales.Add("pt-BR");
            AvaloniaTestHost.Pump();

            var view = Assert.IsType<LocalizationModuleView>(FindModuleHost(window)!.Presenter?.Child);
            var locales = view.GetVisualDescendants()
                .OfType<ListBox>()
                .Single(static list => AutomationProperties.GetName(list) == "Locale list");
            locales.SelectedItem = module.Locales.Items.Single(static item => item.Code == "en");
            AvaloniaTestHost.Pump();
            locales.SelectedItem = module.Locales.Items.Single(static item => item.Code == "pt-BR");
            AvaloniaTestHost.Pump();
            Assert.Equal("pt-BR", module.SelectedLocale);

            module.Entry.Value = "Ola";
            module.SaveEntry();
            AvaloniaTestHost.Pump();

            Assert.Equal("pt-BR", module.SelectedLocale);
            Assert.Equal("pt-BR", Assert.IsType<LocaleItem>(locales.SelectedItem).Code);
            Assert.Equal("greeting", module.SelectedEntry?.KeyText);
            Assert.Equal("Ola", module.Entry.Value);

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task Shell_RendersAnOpenedWorkspaceAndDiagnosticsPanel() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = BuildProvider(out var editor);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            AvaloniaTestHost.Pump();

            var shell = await editor.ShowAsync(
                EditorTestData.Folder(),
                Session(EditorTestData.EmptyBase()),
                TestContext.Current.CancellationToken
            );
            shell.ApplyEdit(EditorTestData.LocalizationEdit());
            AvaloniaTestHost.Pump();

            Assert.True(shell.Checking.IsDirty);
            Assert.Equal(1, shell.Checking.UnsavedCount);
            _ = window.CaptureRenderedFrame();

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task Shell_ProducesNoBindingOrResourceErrors() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            AvaloniaTestHost.Pump();
            var previous = Logger.Sink;
            var collector = new BindingResourceCollector();
            Logger.Sink = collector;

            try
            {
                using var provider = BuildProvider(out var editor);
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var shell = await editor.ShowAsync(EditorTestData.Folder(), Session(EditorTestData.EmptyBase()));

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

            Assert.True(collector.Messages.Count == 0, string.Join(Environment.NewLine, collector.Messages));
        });

    [Fact]
    public Task EditorComposition_ResolvesTheShellAndWindow() =>
        AvaloniaTestHost.Run(() =>
        {
            using var provider = EditorComposition.Build(EditorTestData.Options());
            var window = provider.GetRequiredService<ShellWindow>();

            Assert.NotNull(window.DataContext);
            Assert.IsType<EditorViewModel>(window.DataContext);
        });

    private static ServiceProvider BuildProvider(out EditorViewModel editor)
    {
        var services = new ServiceCollection();
        services.AddSingleton(EditorTestData.Options());
        services.AddSingleton<IEditorDialogs, FakeEditorDialogs>();
        services.AddSingleton<EditorViewModel>();
        services.AddSingleton<ShellWindow>();
        var provider = services.BuildServiceProvider();
        editor = provider.GetRequiredService<EditorViewModel>();
        return provider;
    }

    [Fact]
    public Task DefinitionModule_EachKindShowsTheMatchingForm() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = BuildProvider(out var editor);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            AvaloniaTestHost.Pump();
            var shell = await editor.ShowAsync(
                EditorTestData.Folder(),
                Session(EditorTestData.DefinitionBase()),
                TestContext.Current.CancellationToken
            );

            shell.SelectedModule = shell.Modules.Single(static module => module.Id == "definitions");
            AvaloniaTestHost.Pump();

            var view = Assert.IsType<DefinitionModuleView>(FindModuleHost(window)!.Presenter?.Child);
            var module = Assert.IsType<DefinitionEditorViewModel>(
                shell.Modules.Single(static candidate => candidate.Id == "definitions")
            );
            Assert.Equal(
                (
                    (string[])
                        [
                            "Classes",
                            "Items",
                            "NPCs",
                            "Shops",
                            "Dialogues",
                            "Quests",
                            "Stats",
                            "Vitals",
                            "Slots",
                            "Categories",
                            "Damage",
                            "Rarities",
                            "Weather",
                            "Variables",
                            "Statuses",
                            "Spells",
                            "Areas",
                            "Summons",
                            "Loot",
                            "Effects",
                            "Banks",
                            "Cutscenes",
                            "Crafting places",
                            "Professions",
                            "Recipes",
                            "Staff roles",
                            "Events",
                        ]
                ).Order(StringComparer.Ordinal),
                DefinitionScreen.Kinds(module).Order(StringComparer.Ordinal)
            );

            (int Index, ContentType Kind, Guid ExpectedId)[] expectations =
            [
                (0, ContentType.Of<ClassDefinition>(), EditorTestData.ClassId.Value),
                (1, ContentType.Of<ItemDefinition>(), EditorTestData.ItemId.Value),
                (2, ContentType.Of<NpcDefinition>(), EditorTestData.NpcId.Value),
                (3, ContentType.Of<ShopDefinition>(), EditorTestData.ShopId.Value),
            ];

            foreach (var (index, kind, expectedId) in expectations)
            {
                DefinitionScreen.ChooseKind(view, module, module.Kinds[index].Title);

                Assert.Equal(index, module.SelectedKindIndex);
                Assert.Equal(kind, module.SelectedKind);
                Assert.True(
                    module.SelectedKind == kind && module.CurrentGeneratedForm?.Id == expectedId,
                    FormattableString.Invariant(
                        $"tab {index} selected kind {module.SelectedKind}; expected {expectedId:D}"
                    )
                );
            }

            DefinitionScreen.ChooseKind(view, module, "Staff roles");
            Assert.Equal(25, module.SelectedKindIndex);
            Assert.Equal(ContentType.Of<StaffRoleDefinition>(), module.SelectedKind);
            Assert.NotNull(module.CurrentGeneratedForm);

            window.Close();
            AvaloniaTestHost.Pump();
        });

    [Fact]
    public Task Shell_ShowsPlayControlsAndOutputArea() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = BuildProvider(out var editor);
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var shell = await editor.ShowAsync(EditorTestData.Folder(), Session(EditorTestData.EmptyBase()));
            AvaloniaTestHost.Pump();

            var buttons = window.GetVisualDescendants().OfType<Button>().ToList();
            var play = buttons
                .Where(static button => string.Equals(button.Content?.ToString(), "Play", StringComparison.Ordinal))
                .ToList();
            var stop = buttons
                .Where(static button => string.Equals(button.Content?.ToString(), "Stop", StringComparison.Ordinal))
                .ToList();
            Assert.NotEmpty(play);
            Assert.NotEmpty(stop);
            Assert.All(play, button => Assert.Same(shell.Playing.PlayCommand, button.Command));
            Assert.All(stop, button => Assert.Same(shell.Playing.StopPlayCommand, button.Command));
            var output = window
                .GetVisualDescendants()
                .OfType<ProblemsDock>()
                .Single()
                .FindControl<TextBox>("PlayOutput");
            Assert.NotNull(output);
            Assert.True(output!.IsReadOnly);

            window.Close();
            AvaloniaTestHost.Pump();
        });

    private static ContentControl? FindModuleHost(Window window) =>
        window
            .GetVisualDescendants()
            .OfType<ContentControl>()
            .SingleOrDefault(static host => host.Name == "ModuleHost");

    private static void AssertIconAction(Window window, string name, object command)
    {
        var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button =>
            AutomationProperties.GetName(button) == name
        );
        Assert.Contains("icon", button.Classes);
        Assert.Same(command, button.Command);
    }

    private sealed class BindingResourceCollector : ILogSink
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

    private static ProjectSession Session(ContentSnapshot snapshot) =>
        new(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
}
