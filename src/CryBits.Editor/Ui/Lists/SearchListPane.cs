using System.Collections;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace CryBits.Editor.Ui.Lists;

/// <summary>
/// A search box over a list. Filtering belongs to the view model; the arrow keys move the selection
/// without leaving the search box.
/// </summary>
[TemplatePart("PART_Search", typeof(TextBox))]
[TemplatePart("PART_List", typeof(ListBox))]
public sealed class SearchListPane : TemplatedControl
{
    /// <summary>The entries to show.</summary>
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        ItemsControl.ItemsSourceProperty.AddOwner<SearchListPane>();

    /// <summary>How one entry looks.</summary>
    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty =
        ItemsControl.ItemTemplateProperty.AddOwner<SearchListPane>();

    /// <summary>How the entries are laid out, such as a wrapping grid of pictures.</summary>
    public static readonly StyledProperty<ITemplate<Panel?>> ItemsPanelProperty =
        ItemsControl.ItemsPanelProperty.AddOwner<SearchListPane>();

    static SearchListPane()
    {
        ItemsPanelProperty.OverrideDefaultValue<SearchListPane>(
            new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel())
        );
    }

    /// <summary>The selected entry.</summary>
    public static readonly StyledProperty<object?> SelectedItemProperty = AvaloniaProperty.Register<
        SearchListPane,
        object?
    >(nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>The search text.</summary>
    public static readonly StyledProperty<string?> SearchTextProperty = AvaloniaProperty.Register<
        SearchListPane,
        string?
    >(nameof(SearchText), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>The search box placeholder.</summary>
    public static readonly StyledProperty<string?> SearchHintProperty = AvaloniaProperty.Register<
        SearchListPane,
        string?
    >(nameof(SearchHint), "Search");

    /// <summary>The automation name of the search box.</summary>
    public static readonly StyledProperty<string?> SearchNameProperty = AvaloniaProperty.Register<
        SearchListPane,
        string?
    >(nameof(SearchName));

    /// <summary>The automation name of the list.</summary>
    public static readonly StyledProperty<string?> ListNameProperty = AvaloniaProperty.Register<
        SearchListPane,
        string?
    >(nameof(ListName));

    /// <summary>Runs on a double click.</summary>
    public static readonly StyledProperty<ICommand?> ActivateCommandProperty = AvaloniaProperty.Register<
        SearchListPane,
        ICommand?
    >(nameof(ActivateCommand));

    private ListBox? _list;

    /// <inheritdoc cref="ItemsSourceProperty" />
    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <inheritdoc cref="ItemTemplateProperty" />
    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    /// <inheritdoc cref="ItemsPanelProperty" />
    public ITemplate<Panel?> ItemsPanel
    {
        get => GetValue(ItemsPanelProperty);
        set => SetValue(ItemsPanelProperty, value);
    }

    /// <inheritdoc cref="SelectedItemProperty" />
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <inheritdoc cref="SearchTextProperty" />
    public string? SearchText
    {
        get => GetValue(SearchTextProperty);
        set => SetValue(SearchTextProperty, value);
    }

    /// <inheritdoc cref="SearchHintProperty" />
    public string? SearchHint
    {
        get => GetValue(SearchHintProperty);
        set => SetValue(SearchHintProperty, value);
    }

    /// <inheritdoc cref="SearchNameProperty" />
    public string? SearchName
    {
        get => GetValue(SearchNameProperty);
        set => SetValue(SearchNameProperty, value);
    }

    /// <inheritdoc cref="ListNameProperty" />
    public string? ListName
    {
        get => GetValue(ListNameProperty);
        set => SetValue(ListNameProperty, value);
    }

    /// <inheritdoc cref="ActivateCommandProperty" />
    public ICommand? ActivateCommand
    {
        get => GetValue(ActivateCommandProperty);
        set => SetValue(ActivateCommandProperty, value);
    }

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _list = e.NameScope.Find<ListBox>("PART_List");
        e.NameScope.Find<TextBox>("PART_Search")?.AddHandler(KeyDownEvent, OnSearchKey, RoutingStrategies.Tunnel);
        _list?.DoubleTapped += OnActivate;
    }

    private void OnActivate(object? sender, TappedEventArgs e)
    {
        if (ActivateCommand?.CanExecute(SelectedItem) == true)
        {
            ActivateCommand.Execute(SelectedItem);
        }
    }

    private void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || _list is not { ItemCount: > 0 })
        {
            return;
        }

        _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, _list.ItemCount - 1);
        _list.ScrollIntoView(_list.SelectedIndex);
        e.Handled = true;
    }
}
