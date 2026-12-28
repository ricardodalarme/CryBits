using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace CryBits.Editor.Panels.Properties;

/// <summary>Hosts a <see cref="DefinitionListControl"/> in a XAML form, bound to one list value.</summary>
public sealed class RuleListView : UserControl
{
    /// <summary>The header above the list.</summary>
    public static readonly StyledProperty<string> TitleProperty = AvaloniaProperty.Register<RuleListView, string>(
        nameof(Title),
        string.Empty
    );

    /// <summary>The columns of the list.</summary>
    public static readonly StyledProperty<IReadOnlyList<PropertyGridListColumn>?> ColumnsProperty =
        AvaloniaProperty.Register<RuleListView, IReadOnlyList<PropertyGridListColumn>?>(nameof(Columns));

    /// <summary>The rows being edited.</summary>
    public static readonly StyledProperty<PropertyGridListValue?> ValueProperty = AvaloniaProperty.Register<
        RuleListView,
        PropertyGridListValue?
    >(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    private DefinitionListControl? _list;

    /// <summary>The header above the list.</summary>
    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The columns of the list.</summary>
    public IReadOnlyList<PropertyGridListColumn>? Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>The rows being edited.</summary>
    public PropertyGridListValue? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColumnsProperty || change.Property == TitleProperty)
        {
            Rebuild();
        }
        else if (change.Property == ValueProperty && _list is not null && !ReferenceEquals(change.NewValue, _editing))
        {
            _list.SetValue(Value);
        }
    }

    // The value the list itself just committed, which it already shows.
    private PropertyGridListValue? _editing;

    private void Rebuild()
    {
        if (Columns is not { Count: > 0 } columns || string.IsNullOrEmpty(Title))
        {
            return;
        }

        _list = new DefinitionListControl(Title, columns, Value);
        _list.ValueCommitted += (_, value) =>
        {
            _editing = value;
            SetCurrentValue(ValueProperty, value);
            _editing = null;
        };
        Content = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = Title, FontSize = 11 },
                _list,
            },
        };
    }
}
