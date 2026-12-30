using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Problems;

/// <summary>Severity, message, location and a way to the source, one problem a row.</summary>
public sealed partial class ProblemsTable : UserControl
{
    /// <summary>The problems, as <see cref="DiagnosticItemViewModel"/> rows.</summary>
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        ItemsControl.ItemsSourceProperty.AddOwner<ProblemsTable>();

    /// <summary>The selected problem.</summary>
    public static readonly StyledProperty<object?> SelectedItemProperty = AvaloniaProperty.Register<
        ProblemsTable,
        object?
    >(nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>The automation name of the list.</summary>
    public static readonly StyledProperty<string> ListNameProperty = AvaloniaProperty.Register<ProblemsTable, string>(
        nameof(ListName),
        "Problem list"
    );

    /// <summary>Creates the table.</summary>
    public ProblemsTable()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <inheritdoc cref="ListNameProperty" />
    public string ListName
    {
        get => GetValue(ListNameProperty);
        set => SetValue(ListNameProperty, value);
    }

    /// <inheritdoc cref="ItemsSourceProperty" />
    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <inheritdoc cref="SelectedItemProperty" />
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }
}
