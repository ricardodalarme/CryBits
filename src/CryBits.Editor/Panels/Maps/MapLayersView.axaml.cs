using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The tile layers, which one is painted on and which are shown.</summary>
public sealed partial class MapLayersView : UserControl
{
    private readonly ListBox _list;

    /// <summary>Creates the view.</summary>
    public MapLayersView()
    {
        AvaloniaXamlLoader.Load(this);
        _list = this.FindControl<ListBox>("List")!;
        // Before the name box and the kind switch, which have their own use for Enter.
        _list.AddHandler(KeyDownEvent, OnEditKeys, RoutingStrategies.Tunnel);
        // After them, so Delete in the name box only deletes text.
        _list.AddHandler(KeyDownEvent, OnDeleteKey);
        _list.DoubleTapped += OnDoubleTapped;
        _list.AddHandler(GotFocusEvent, OnNameFocused);
    }

    private MapLayers? Layers => (DataContext as MapEditorViewModel)?.Layers;

    private void OnEditKeys(object? sender, KeyEventArgs e)
    {
        if (Layers is not { } layers)
        {
            return;
        }

        var editing = layers.Editing;
        if (e.Key == Key.F2 && layers.Selected is MapLayerRow { IsEditing: false } selected)
        {
            layers.Edit(selected);
        }
        else if (e.Key == Key.Escape && editing is not null)
        {
            layers.CancelEdit();
            FocusSelected();
        }
        else if (e.Key == Key.Enter && editing is not null && IsInRow(e.Source, editing))
        {
            if (layers.Save(editing))
            {
                FocusSelected();
            }
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private void OnDeleteKey(object? sender, KeyEventArgs e)
    {
        // Delete pressed in the row being edited never removes its layer.
        if (e.Key == Key.Delete && Layers is { } layers && !(layers.Editing is { } row && IsInRow(e.Source, row)))
        {
            if (layers.DeleteCommand.CanExecute(null))
            {
                layers.DeleteCommand.Execute(null);
            }

            e.Handled = true;
        }
    }

    // The kind switch has items of its own, so the row is looked for among the parents of the source.
    private static bool IsInRow(object? source, MapLayerRow row) =>
        source is Visual visual
        && visual.GetSelfAndVisualAncestors().Any(ancestor => (ancestor as Control)?.DataContext == row);

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (
            Layers is { } layers
            && e.Source is Control { DataContext: MapLayerRow { IsEditing: false } row } source
            && source.FindAncestorOfType<Button>(includeSelf: true) is null
        )
        {
            layers.Edit(row);
        }
    }

    // The kind switch under the name box has to be in sight too, also at the bottom of a long list.
    private void OnNameFocused(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox { Parent: Control row })
        {
            Dispatcher.UIThread.Post(row.BringIntoView, DispatcherPriority.Background);
        }
    }

    // The keyboard stays in the list after the name box goes away.
    private void FocusSelected() =>
        Dispatcher.UIThread.Post(
            () => _list.ContainerFromItem(_list.SelectedItem!)?.Focus(),
            DispatcherPriority.Background
        );
}
