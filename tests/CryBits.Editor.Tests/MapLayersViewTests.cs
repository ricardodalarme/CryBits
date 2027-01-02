using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Maps;

namespace CryBits.Editor.Tests;

/// <summary>The keys and clicks of the Layers pane.</summary>
public sealed class MapLayersViewTests
{
    [Fact]
    public Task F2_edits_a_row_in_place_enter_saves_and_escape_cancels() =>
        RunAsync(
            (window, module) =>
            {
                var list = window.GetVisualDescendants().OfType<ListBox>().First();
                list.ContainerFromItem(module.Layers.Selected!)!.Focus();

                Press(window, PhysicalKey.F2);
                var box = NameBox(window);
                Assert.True(box.IsFocused);
                // Delete in the name box is text editing, not deleting the layer.
                box.CaretIndex = 0;
                Press(window, PhysicalKey.Delete);
                Assert.Equal("round", box.Text);
                Press(window, PhysicalKey.Escape);
                Assert.Null(module.Layers.Editing);
                Assert.NotNull(module.Layers.Find("Ground"));

                Press(window, PhysicalKey.F2);
                box = NameBox(window);
                box.Text = "Floor";
                Press(window, PhysicalKey.Enter);

                Assert.Null(module.Layers.Editing);
                Assert.NotNull(module.Layers.Find("Floor"));
            }
        );

    [Fact]
    public Task The_name_box_takes_the_keyboard_every_time_a_row_is_edited() =>
        RunAsync(
            (window, module) =>
            {
                Click(window, Named<Button>(window, "Edit Ground layer"));
                Assert.True(NameBox(window).IsFocused);
                Press(window, PhysicalKey.Escape);

                Click(window, Named<Button>(window, "Edit Ground layer"));
                Assert.True(NameBox(window).IsFocused);
                Press(window, PhysicalKey.Enter);
                Assert.Null(module.Layers.Editing);

                Press(window, PhysicalKey.F2);
                Assert.True(NameBox(window).IsFocused);
                Press(window, PhysicalKey.Escape);

                var name = window
                    .GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Single(static text => text.IsEffectivelyVisible && text.Text == "Ground");
                Click(window, name);
                Click(window, name);
                Assert.True(NameBox(window).IsFocused);
            }
        );

    [Fact]
    public Task Enter_on_the_kind_switch_saves_the_chosen_kind() =>
        RunAsync(
            (window, module) =>
            {
                Click(window, Named<Button>(window, "Edit Ground layer"));
                Click(window, KindChoice(window, "Fringe"));
                Press(window, PhysicalKey.Enter);

                Assert.Null(module.Layers.Editing);
                Assert.Equal(MapLayerKind.Fringe, module.Layers.Find("Ground")!.Kind);
            }
        );

    [Fact]
    public Task Delete_on_the_kind_switch_keeps_the_edited_layer() =>
        RunAsync(
            (window, module) =>
            {
                Click(window, Named<Button>(window, "Edit Ground layer"));
                Click(window, KindChoice(window, "Fringe"));
                Press(window, PhysicalKey.Delete);

                Assert.NotNull(module.Layers.Find("Ground"));
                Assert.NotNull(module.Layers.Editing);
            }
        );

    private static Task RunAsync(Action<Window, MapEditorViewModel> test) =>
        AvaloniaTestHost.Run(() =>
        {
            using var session = new ProjectSession(MapTestData.PaintableBase(), new FakeContentStore());
            using var module = new MapEditorViewModel(session);
            // A second ground layer, so that Ground may be deleted or turned into fringe.
            module.Layers.Add(MapLayerKind.Ground, "Paths");
            module.Layers.Selected = module
                .Layers.Rows.OfType<MapLayerRow>()
                .Single(static row => row.Name == "Ground");
            var window = new Window
            {
                Width = 320,
                Height = 400,
                Content = new MapLayersView { DataContext = module },
            };
            window.Show();
            AvaloniaTestHost.Pump();
            test(window, module);
            window.Close();
        });

    private static T Named<T>(Window window, string name)
        where T : Control =>
        window
            .GetVisualDescendants()
            .OfType<T>()
            .Single(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == name);

    private static TextBox NameBox(Window window) => Named<TextBox>(window, "Layer name");

    private static ListBoxItem KindChoice(Window window, string kind) =>
        Named<ListBox>(window, "Layer kind")
            .GetVisualDescendants()
            .OfType<ListBoxItem>()
            .Single(item => item.Content as string == kind);

    private static void Click(Window window, Control control)
    {
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        AvaloniaTestHost.Pump();
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        AvaloniaTestHost.Pump();
    }
}
