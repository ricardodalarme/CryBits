using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using System.Globalization;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// Edits an immutable list field inside a property-grid cell: one row per value, an add button and a
/// remove button on each row.
/// </summary>
public sealed class DefinitionListControl : UserControl
{
    private readonly IReadOnlyList<PropertyGridListColumn> _columns;
    private readonly string _displayName;
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly StackPanel _root;
    private PropertyGridListValue _value = new([]);
    private bool _updating;

    /// <summary>Creates the list editor.</summary>
    public DefinitionListControl(
        string displayName,
        IReadOnlyList<PropertyGridListColumn> columns,
        PropertyGridListValue? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentNullException.ThrowIfNull(columns);

        _displayName = displayName;
        _columns = columns;

        var add = new Button
        {
            Content = FormattableString.Invariant($"Add {displayName}"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(add, FormattableString.Invariant($"Add {displayName}"));
        add.Click += (_, _) => AddRow();

        _root = new StackPanel
        {
            Spacing = 4,
            Children = { _rows, add },
        };
        Content = _root;
        AutomationProperties.SetName(this, displayName);
        SetValue(value);
    }

    /// <summary>Raised when a row was added, removed, or edited.</summary>
    public event EventHandler<PropertyGridListValue>? ValueCommitted;

    /// <summary>Shows a value without committing an edit.</summary>
    public void SetValue(PropertyGridListValue? value)
    {
        _value = value ?? new PropertyGridListValue([]);
        _updating = true;
        try
        {
            Rebuild();
        }
        finally
        {
            _updating = false;
        }
    }

    private void Rebuild()
    {
        _rows.Children.Clear();
        for (var index = 0; index < _value.Rows.Count; index++)
        {
            _rows.Children.Add(BuildRow(index, _value.Rows[index]));
        }
    }

    private Control BuildRow(int index, PropertyGridListRow row)
    {
        // Rows whose fields depend on their kind are labelled cards; plain rows stay one grid line.
        if (_columns.Any(static column => column.VisibleFor is not null))
        {
            return BuildCard(index, row);
        }

        var grid = new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = new ColumnDefinitions(string.Join(',', _columns.Select(static _ => "*")) + ",Auto"),
        };

        for (var columnIndex = 0; columnIndex < _columns.Count; columnIndex++)
        {
            var column = _columns[columnIndex];
            var value = columnIndex < row.Values.Length ? row.Values[columnIndex] : column.DefaultValue;
            var cell = BuildCell(index, columnIndex, column, value);
            Grid.SetColumn(cell, columnIndex);
            grid.Children.Add(cell);
        }

        var actions = BuildActions(index);
        Grid.SetColumn(actions, _columns.Count);
        grid.Children.Add(actions);
        return grid;
    }

    private Control BuildCard(int index, PropertyGridListRow row)
    {
        var fields = new WrapPanel { Orientation = Orientation.Horizontal };
        var kind = row.Values.Length > 0 ? row.Values[0] : null;
        for (var columnIndex = 0; columnIndex < _columns.Count; columnIndex++)
        {
            var column = _columns[columnIndex];
            if (column.VisibleFor is { } visible && !visible(kind))
            {
                continue;
            }

            var value = columnIndex < row.Values.Length ? row.Values[columnIndex] : column.DefaultValue;
            var cell = new StackPanel
            {
                Spacing = 2,
                Margin = new Thickness(0, 0, 8, 6),
                Children =
                {
                    new TextBlock { Text = column.DisplayName, FontSize = 11 },
                    BuildCell(index, columnIndex, column, value),
                },
            };
            cell.Width = column.NestedColumns is null ? 170 : double.NaN;
            fields.Children.Add(cell);
        }

        var actions = BuildActions(index);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        return new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = Avalonia.Media.Brushes.Gray,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6),
            Child = new StackPanel { Children = { actions, fields } },
        };
    }

    private StackPanel BuildActions(int index)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var up = new Button
        {
            Content = "↑",
            IsEnabled = index > 0,
        };
        AutomationProperties.SetName(up, FormattableString.Invariant($"Move {_displayName} row {index + 1} up"));
        up.Click += (_, _) => MoveRow(index, -1);
        actions.Children.Add(up);

        var down = new Button
        {
            Content = "↓",
            IsEnabled = index < _value.Rows.Count - 1,
        };
        AutomationProperties.SetName(down, FormattableString.Invariant($"Move {_displayName} row {index + 1} down"));
        down.Click += (_, _) => MoveRow(index, 1);
        actions.Children.Add(down);

        var remove = new Button
        {
            Content = "✕",
            VerticalAlignment = VerticalAlignment.Center,
        };
        var removeName = FormattableString.Invariant($"Remove {_displayName} row {index + 1}");
        AutomationProperties.SetName(remove, removeName);
        remove.Click += (_, _) => RemoveRow(index);
        actions.Children.Add(remove);
        return actions;
    }

    private Control BuildCell(int rowIndex, int columnIndex, PropertyGridListColumn column, object? value)
    {
        var automationName = FormattableString.Invariant(
            $"{_displayName} row {rowIndex + 1} {column.DisplayName}");

        if (column.NestedColumns is { Count: > 0 } nestedColumns)
        {
            var nestedValue = value as PropertyGridListValue ?? new PropertyGridListValue([]);
            var nested = new DefinitionListControl(automationName, nestedColumns, nestedValue);
            nested.ValueCommitted += (_, next) => UpdateCell(rowIndex, columnIndex, next);
            return nested;
        }

        if (column.Choices is { } choices)
        {
            var current = value as ReferenceChoice ?? ReferenceChoice.None;
            var picker = new ReferencePickerControl(
                automationName,
                choices,
                column.CanClear,
                current);
            picker.ChoiceCommitted += (_, choice) =>
                UpdateCell(rowIndex, columnIndex, choice ?? ReferenceChoice.None);
            return picker;
        }

        if (column.Options is { } options)
        {
            var combo = new ComboBox
            {
                ItemsSource = options,
                SelectedItem = value is not null && options.Contains(value) ? value : options.FirstOrDefault(),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(combo, automationName);
            combo.SelectionChanged += (_, _) =>
            {
                if (!_updating && combo.SelectedItem is not null)
                {
                    UpdateCell(rowIndex, columnIndex, combo.SelectedItem);
                }
            };
            return combo;
        }

        if (column.ValueType == typeof(bool))
        {
            var check = new CheckBox
            {
                IsChecked = value is bool flag && flag,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(check, automationName);
            check.IsCheckedChanged += (_, _) =>
            {
                if (!_updating)
                {
                    UpdateCell(rowIndex, columnIndex, check.IsChecked == true);
                }
            };
            return check;
        }

        if (column.ValueType == typeof(int) || column.ValueType == typeof(long))
        {
            var numeric = new WholeNumberField { HorizontalAlignment = HorizontalAlignment.Stretch };
            if (column.ValueType == typeof(long))
            {
                numeric.Minimum = long.MinValue;
                numeric.Maximum = long.MaxValue;
            }

            if (column.Minimum is { } minimum)
            {
                numeric.Minimum = Math.Max(numeric.Minimum, (decimal)Math.Clamp(minimum, -1e28, 1e28));
            }

            if (column.Maximum is { } maximum)
            {
                numeric.Maximum = Math.Min(numeric.Maximum, (decimal)Math.Clamp(maximum, -1e28, 1e28));
            }

            numeric.Value = value is null
                ? 0
                : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            AutomationProperties.SetName(numeric, automationName);
            numeric.LostFocus += (_, _) => CommitNumber();
            numeric.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter)
                {
                    return;
                }

                CommitNumber();
                e.Handled = true;
            };

            void CommitNumber()
            {
                if (_updating || numeric.IsRejected || numeric.Value is not { } number)
                {
                    return;
                }

                if (column.ValueType == typeof(long))
                {
                    UpdateCell(rowIndex, columnIndex, decimal.ToInt64(decimal.Truncate(number)));
                }
                else
                {
                    UpdateCell(rowIndex, columnIndex, decimal.ToInt32(decimal.Truncate(number)));
                }
            }

            return numeric;
        }

        var text = new TextBox
        {
            Text = value as string ?? string.Empty,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(text, automationName);
        text.LostFocus += (_, _) => CommitText();
        text.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            CommitText();
            e.Handled = true;
        };

        void CommitText()
        {
            var next = text.Text ?? string.Empty;
            if (_updating || string.Equals(next, value as string ?? string.Empty, StringComparison.Ordinal))
            {
                return;
            }

            UpdateCell(rowIndex, columnIndex, next);
        }

        return text;
    }

    private void AddRow()
    {
        if (_updating)
        {
            return;
        }

        var rows = _value.Rows.ToList();
        rows.Add(new PropertyGridListRow([.. _columns.Select(static column => column.DefaultValue)]));
        Commit(new PropertyGridListValue(rows));
    }

    private void RemoveRow(int index)
    {
        if (_updating || index < 0 || index >= _value.Rows.Count)
        {
            return;
        }

        var rows = _value.Rows.ToList();
        rows.RemoveAt(index);
        Commit(new PropertyGridListValue(rows));
    }

    private void MoveRow(int index, int delta)
    {
        if (_updating || index < 0 || index >= _value.Rows.Count)
        {
            return;
        }

        var target = index + delta;
        if (target < 0 || target >= _value.Rows.Count)
        {
            return;
        }

        var rows = _value.Rows
            .Select(static row => new PropertyGridListRow([.. row.Values]))
            .ToList();
        (rows[index], rows[target]) = (rows[target], rows[index]);
        Commit(new PropertyGridListValue(rows));
    }

    private void UpdateCell(int rowIndex, int columnIndex, object? value)
    {
        if (_updating || rowIndex < 0 || rowIndex >= _value.Rows.Count)
        {
            return;
        }

        var rows = _value.Rows
            .Select(static row => new PropertyGridListRow([.. row.Values]))
            .ToList();
        rows[rowIndex].Values[columnIndex] = value;
        Commit(new PropertyGridListValue(rows));
    }

    private void Commit(PropertyGridListValue value)
    {
        _value = value;
        _updating = true;
        try
        {
            Rebuild();
        }
        finally
        {
            _updating = false;
        }

        ValueCommitted?.Invoke(this, value);
    }
}
