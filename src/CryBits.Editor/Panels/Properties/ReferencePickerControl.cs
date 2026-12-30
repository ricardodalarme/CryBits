using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// A searchable reference picker for property-grid rows: a button showing the chosen value, a popup
/// with search and thumbnails, and a clear button.
/// </summary>
public sealed class ReferencePickerControl : UserControl
{
    private readonly IReadOnlyList<ReferenceChoice> _choices;
    private readonly Button _button = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Left,
    };

    private readonly Button _clear = new() { Content = "Clear", VerticalAlignment = VerticalAlignment.Center };

    private readonly Popup _popup = new()
    {
        Placement = PlacementMode.BottomEdgeAlignedLeft,
        IsLightDismissEnabled = true,
    };

    private readonly TextBox _search = new() { PlaceholderText = "Search" };
    private readonly ListBox _list = new() { MinWidth = 180, MaxHeight = 220 };

    private ReferenceChoice _value = ReferenceChoice.None;
    private bool _updating;
    private TopLevel? _keyRoot;

    /// <summary>Creates the picker.</summary>
    /// <param name="displayName">The row name used for automation and clear-button text.</param>
    /// <param name="choices">The choices offered, including the empty choice when the row can clear.</param>
    /// <param name="canClear">Whether the clear button can clear the reference.</param>
    /// <param name="value">The current choice.</param>
    public ReferencePickerControl(
        string displayName,
        IReadOnlyList<ReferenceChoice> choices,
        bool canClear,
        ReferenceChoice? value
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        _choices = choices;
        var column = new Grid { ColumnDefinitions = [with("*,Auto")], ColumnSpacing = 4 };
        column.Children.Add(_button);
        Grid.SetColumn(_clear, 1);
        _clear.IsVisible = canClear;
        column.Children.Add(_clear);
        Grid.SetColumnSpan(_popup, 2);
        column.Children.Add(_popup);
        Content = column;

        _button.Click += (_, _) => Open();
        _clear.Click += (_, _) => Commit(ReferenceChoice.None);
        _search.TextChanged += (_, _) =>
        {
            // Narrowing the list is not choosing.
            _updating = true;
            ApplyFilter();
            _updating = false;
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (_updating || _list.SelectedItem is not ReferenceChoice selected)
            {
                return;
            }

            Commit(selected);
        };

        _list.ItemTemplate = new FuncDataTemplate<ReferenceChoice>(
            static (choice, _) => RowView(choice),
            supportsRecycling: true
        );

        var popupContent = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                _search,
                new ScrollViewer { Content = _list },
            },
        };
        _popup.PlacementTarget = _button;
        _popup.Child = new Border { Padding = new Thickness(8), Child = popupContent };

        AutomationProperties.SetName(this, displayName);
        AutomationProperties.SetName(_button, FormattableString.Invariant($"{displayName}: choose"));
        AutomationProperties.SetName(_clear, FormattableString.Invariant($"Clear {displayName}"));
        AutomationProperties.SetName(_search, FormattableString.Invariant($"Search {displayName}"));
        AutomationProperties.SetName(_list, FormattableString.Invariant($"{displayName} choices"));

        SetValue(value);
    }

    /// <summary>Raised after the author picks or clears a choice.</summary>
    public event EventHandler<ReferenceChoice?>? ChoiceCommitted;

    /// <summary>Updates the visible value without committing it.</summary>
    /// <param name="value">The current choice.</param>
    public void SetValue(ReferenceChoice? value)
    {
        _value = Normalize(value);
        var shown = _choices.FirstOrDefault(choice => string.Equals(choice.Id, _value.Id, StringComparison.Ordinal))
            ?? _value;
        _button.Content = RowView(shown);
        _clear.IsEnabled = shown is not null && !_value.IsNone;
        _updating = true;
        try
        {
            ApplyFilter();
        }
        finally
        {
            _updating = false;
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Nox's property grid tunnels Up, Down and Escape away from any text box below it, popups included.
        // Only a handler above the grid runs first.
        _keyRoot = TopLevel.GetTopLevel(this);
        _keyRoot?.AddHandler(KeyDownEvent, OnSearchKey, RoutingStrategies.Tunnel);
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _keyRoot?.RemoveHandler(KeyDownEvent, OnSearchKey);
        _keyRoot = null;
        base.OnDetachedFromVisualTree(e);
    }

    // The keys stay in the search box: arrows move the highlight, Enter chooses, Escape gives up.
    private void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Source != _search)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down or Key.Up when _list.ItemCount > 0:
                _updating = true;
                _list.SelectedIndex = Math.Clamp(
                    _list.SelectedIndex + (e.Key == Key.Down ? 1 : -1),
                    0,
                    _list.ItemCount - 1
                );
                _updating = false;
                _list.ScrollIntoView(_list.SelectedIndex);
                break;
            case Key.Enter when (_list.SelectedItem ?? _list.Items.FirstOrDefault()) is ReferenceChoice choice:
                Commit(choice);
                _button.Focus();
                break;
            case Key.Escape:
                _popup.IsOpen = false;
                _button.Focus();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Open()
    {
        _search.Text = string.Empty;
        _updating = true;
        try
        {
            ApplyFilter();
        }
        finally
        {
            _updating = false;
        }

        _popup.IsOpen = true;
        Dispatcher.UIThread.Post(() => _search.Focus(), DispatcherPriority.Input);
    }

    private void Commit(ReferenceChoice? choice)
    {
        var next = Normalize(choice);
        _popup.IsOpen = false;
        if (next == _value)
        {
            return;
        }

        SetValue(next);
        ChoiceCommitted?.Invoke(this, next);
    }

    private void ApplyFilter()
    {
        var query = _search.Text?.Trim() ?? string.Empty;
        ReferenceChoice[] visible =
        [
            .. _choices.Where(choice =>
                !choice.IsNone
                && (query.Length == 0 || choice.Label.Contains(query, StringComparison.OrdinalIgnoreCase))
            ),
        ];
        _list.ItemsSource = visible;
        _list.SelectedItem = visible.FirstOrDefault(choice =>
            string.Equals(choice.Id, _value.Id, StringComparison.Ordinal)
        );
    }

    private static ReferenceChoice Normalize(ReferenceChoice? choice) =>
        choice is null || choice.IsNone ? ReferenceChoice.None : choice;

    private static Control RowView(ReferenceChoice? choice)
    {
        if (choice is null)
        {
            return new TextBlock { Text = "None", VerticalAlignment = VerticalAlignment.Center };
        }

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (Thumbnail(choice.ThumbnailPath) is { } image)
        {
            row.Children.Add(image);
        }

        row.Children.Add(new TextBlock { Text = choice.Label, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static Image? Thumbnail(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var image = new Image
            {
                Source = new Bitmap(path),
                Width = 16,
                Height = 16,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
            };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
            return image;
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
