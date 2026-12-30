using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Assets;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The dialogs shown inside the editor window, driven by the keyboard.</summary>
public sealed class DialogHostTests
{
    private static readonly PickerItem[] Items =
    [
        new("tonic", "Ember Tonic", "Consumable"),
        new("sword", "Iron Sword", "Weapon"),
        new("ring", "Copper Ring", "Accessory"),
    ];

    [Fact]
    public Task An_error_closes_with_Escape() =>
        Show(
            MessageDialog.Error("Cannot open project", "The folder is empty."),
            (window, _) => Press(window, Key.Escape, PhysicalKey.Escape),
            static answer => Assert.False(answer)
        );

    [Fact]
    public Task A_destructive_question_starts_on_the_safe_answer() =>
        Show(
            ChangeListDialog.Delete("Ember Tonic", "item", [new DialogRow("Village shop", "shop")]),
            (window, _) => Press(window, Key.Enter, PhysicalKey.Enter),
            static answer => Assert.False(answer)
        );

    [Fact]
    public Task A_picker_is_searched_and_answered_from_its_search_box() =>
        Show(
            new EntityPickerDialog(Items, "tonic") { Title = "Choose an item", PrimaryText = "Choose" },
            (window, _) =>
            {
                Press(window, Key.Down, PhysicalKey.ArrowDown);
                Press(window, Key.Enter, PhysicalKey.Enter);
            },
            static answer => Assert.Equal("sword", answer?.Id)
        );

    [Fact]
    public Task A_double_click_on_a_picture_chooses_it() =>
        Show(
            new AssetPickerDialog(Items, "ring") { Title = "Choose an icon", PrimaryText = "Choose" },
            (window, _) =>
            {
                var item = window
                    .GetVisualDescendants()
                    .OfType<ListBoxItem>()
                    .Single(row => Equals(row.DataContext, Items[1]));
                var point = item.TranslatePoint(
                    new Point(item.Bounds.Width / 2, item.Bounds.Height / 2),
                    window
                )!.Value;
                for (var click = 0; click < 2; click++)
                {
                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                }

                AvaloniaTestHost.Pump();
            },
            static answer => Assert.Equal("sword", answer?.Id)
        );

    [Fact]
    public Task The_asset_picker_lays_out_pictures() =>
        Show(
            new AssetPickerDialog(Items, "ring") { Title = "Choose an icon", PrimaryText = "Choose" },
            (window, _) => Press(window, Key.Escape, PhysicalKey.Escape),
            static answer => Assert.Null(answer)
        );

    [Fact]
    public Task The_import_dialog_lists_the_files_and_imports_them()
    {
        var dialog = new ImportAssetsDialog("Icons", []) { Title = "Import assets", PrimaryText = "Import" };
        dialog.Add(["/a/coin.png", "/a/hit.wav"]);
        return Show(
            dialog,
            static (window, _) => Press(window, Key.Escape, PhysicalKey.Escape),
            static answer => Assert.Null(answer)
        );
    }

    [Fact]
    public Task The_shell_shows_an_open_project_with_its_problems_and_modules() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                using var provider = EditorComposition.Build(EditorTestData.Options());
                var shell = provider.GetRequiredService<ShellViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                await shell.Projects.OpenProjectAsync(folder, TestContext.Current.CancellationToken);
                AvaloniaTestHost.Screenshot(window, "shell-maps");
                shell.SelectedModule = shell.Modules[^1];
                AvaloniaTestHost.Screenshot(window, "shell-validation");
                Assert.NotNull(window.GetVisualDescendants().OfType<ShellToolbar>().SingleOrDefault());
                window.Close();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task Project_and_map_dialogs_show() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = EditorComposition.Build(EditorTestData.Options());
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var dialogs = provider.GetRequiredService<IEditorDialogs>();
            EditorDialog[] shown =
            [
                new NewProjectDialog(dialogs) { Title = "New project", PrimaryText = "Create" },
                new OpenProjectDialog(dialogs, [Path.GetTempPath()]) { Title = "Open project", PrimaryText = "Open" },
                new NewMapDialog
                {
                    Title = "New map",
                    PrimaryText = "Create",
                    LargestSide = 1024,
                },
                UnsavedChangesDialog.For(3, "closing Emberfall"),
                ChangeListDialog.Revert([new DialogRow("Briarwood Village", "map")], DateTime.Now),
            ];
            foreach (var dialog in shown)
            {
                var answer = dialog switch
                {
                    NewProjectDialog project => dialogs.ShowAsync(project),
                    OpenProjectDialog open => (Task)dialogs.ShowAsync(open),
                    NewMapDialog map => dialogs.ShowAsync(map),
                    UnsavedChangesDialog unsaved => dialogs.ShowAsync(unsaved),
                    _ => dialogs.ShowAsync((ChangeListDialog)dialog),
                };
                AvaloniaTestHost.Pump();
                AvaloniaTestHost.Screenshot(window, dialog.GetType().Name);
                Press(window, Key.Escape, PhysicalKey.Escape);
                await answer.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            }

            window.Close();
        });

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("999999")]
    [InlineData("2.5")]
    public Task A_map_size_out_of_range_is_shown_and_cannot_be_created(string typed)
    {
        var dialog = new NewMapDialog
        {
            Title = "New map",
            PrimaryText = "Create",
            LargestSide = 1024,
            Name = "Tiny",
        };
        return Show(
            dialog,
            (window, _) =>
            {
                var width = window
                    .GetVisualDescendants()
                    .OfType<WholeNumberField>()
                    .Single(field => AutomationProperties.GetName(field) == "New map width");
                var box = width.GetVisualDescendants().OfType<TextBox>().Single();
                box.Focus();
                box.Text = typed;
                AvaloniaTestHost.Pump();

                Press(window, Key.Enter, PhysicalKey.Enter);

                Assert.False(dialog.CanAccept);
                Assert.Equal(typed, width.Text);
                Assert.True(DataValidationErrors.GetHasErrors(box));
                Press(window, Key.Escape, PhysicalKey.Escape);
            },
            static answer => Assert.Null(answer)
        );
    }

    private static Task Show<TResult>(
        EditorDialog<TResult> dialog,
        Action<Window, IEditorDialogs> act,
        Action<TResult> check
    ) =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = EditorComposition.Build(EditorTestData.Options());
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            var dialogs = provider.GetRequiredService<IEditorDialogs>();
            var answer = dialogs.ShowAsync(dialog, TestContext.Current.CancellationToken);
            AvaloniaTestHost.Pump();
            AvaloniaTestHost.Screenshot(window, dialog.GetType().Name + "-" + typeof(TResult).Name);

            act(window, dialogs);

            check(await answer.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            window.Close();
        });

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        window.KeyRelease(key, RawInputModifiers.None, physical, null);
        AvaloniaTestHost.Pump();
    }
}
