using CryBits.Content.Localization;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Ui.Controls;
using Nox.Avalonia;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>
/// A list of rows. Each cell is a field of its own; a change writes the whole list. As cards every row
/// shows all of its cells, as a table the row shows the columns the layout names.
/// </summary>
internal sealed partial class ListFieldViewModel : FieldViewModel
{
    private const int TableColumns = 6;
    private readonly FieldContext _context;
    private readonly HashSet<string>? _rowColumns;
    private PropertyGridListValue _value = new([]);

    public ListFieldViewModel(FieldBinding binding, FieldContext context)
        : base(binding)
    {
        _context = context;
        if (context.Lists.TryGetValue(binding.Name, out var style))
        {
            _rowColumns = [.. style.RowColumns];
        }
        else if (
            Shown.All(static column => column.VisibleFor is null && column.NestedColumns is null)
            && Shown.Count() <= TableColumns
        )
        {
            _rowColumns = [.. Shown.Select(static column => column.Name)];
        }

        AddCommand = new RelayCommand(() => Add(null));
        RemoveRowCommand = new RelayCommand<ListRowViewModel>(row => Remove(row.Index));
        MoveRowCommand = new RelayCommand<RuleMove>(move => Move(((ListRowViewModel)move.Rule).Index, move.Offset));
    }

    /// <summary>What can be added, for lists whose rows are of many kinds.</summary>
    public AddMenuViewModel? AddMenu
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool HasAddMenu => AddMenu is not null && !AddElsewhere;

    /// <summary>Whether another view shows the add menu of this list.</summary>
    public bool AddElsewhere
    {
        get;
        set
        {
            SetProperty(ref field, value);
            OnPropertyChanged(nameof(HasAddMenu));
        }
    }

    public bool HasAddButton => AddMenu is null && !AddElsewhere;

    private IReadOnlyList<PropertyGridListColumn> Columns => Binding.Columns!();

    public IReadOnlyList<ListRowViewModel> Rows
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public int Count => _value.Rows.Count;

    /// <summary>Whether the rows are rules that can hold groups of rules.</summary>
    public bool IsRules => Columns.Any(static column => column.IsGroup);

    public IReadOnlyList<ListRowViewModel> RuleRows => IsRules ? Rows : [];

    public IReadOnlyList<ListRowViewModel> CardRows => IsCards ? Rows : [];

    public IReadOnlyList<ListRowViewModel> TableRows => IsTable ? Rows : [];

    public RelayCommand<ListRowViewModel> RemoveRowCommand { get; }

    public RelayCommand<RuleMove> MoveRowCommand { get; }

    public bool IsTable => _rowColumns is not null && !IsRules;

    public bool IsCards => !IsTable && !OneAtATime && !IsRules;

    /// <summary>Whether only the selected row is shown, as where another part of the screen picks it.</summary>
    public bool OneAtATime
    {
        get;
        set
        {
            SetProperty(ref field, value);
            OnPropertyChanged(nameof(IsCards));
        }
    }

    /// <summary>Whether another view moves and removes the rows of this list.</summary>
    public bool ActionsElsewhere { get; set; }

    /// <summary>The column headers of a table.</summary>
    public IReadOnlyList<ListCell> Header => IsTable && Rows.Count > 0 && Columns.Count > 1 ? Rows[0].Cells : [];

    public bool HasHeader => Header.Count > 0;

    public string AddName => $"Add {Name}";

    /// <summary>The height of the column headers, which the row actions beside the table leave free.</summary>
    public double HeaderHeight
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public Action<double> ReportHeader => height => HeaderHeight = height;

    public RelayCommand AddCommand { get; }

    public ListRowViewModel? SelectedRow
    {
        get;
        set
        {
            field?.IsSelected = false;
            SetProperty(ref field, value);
            value?.IsSelected = true;
            OnPropertyChanged(nameof(HasDetails));
            OnPropertyChanged(nameof(DetailTitle));
            OnPropertyChanged(nameof(HasOne));
        }
    }

    public bool HasOne => OneAtATime && SelectedRow is not null;

    public bool HasDetails => IsTable && SelectedRow is { Details.Count: > 0 };

    public string DetailTitle => SelectedRow is { } row ? $"{Label}, row {row.Number}" : string.Empty;

    private IEnumerable<PropertyGridListColumn> Shown =>
        Columns.Where(static column => column.ValueType != typeof(LocalizationKey));

    // Rule lists read their columns from the draft, which can arrive after the list was made.
    protected override void RefreshChoices()
    {
        if (AddMenu is null && BuildAddMenu() is { } menu)
        {
            AddMenu = menu;
            OnPropertyChanged(nameof(HasAddMenu));
            OnPropertyChanged(nameof(HasAddButton));
        }
    }

    public override void Flush()
    {
        foreach (var cell in Rows.SelectMany(static row => row.All).ToArray())
        {
            cell.Field.Flush();
        }
    }

    public override void Detach()
    {
        base.Detach();
        foreach (var cell in Rows.SelectMany(static row => row.All))
        {
            cell.Field.Detach();
        }
    }

    public void Move(int index, int delta)
    {
        var target = index + delta;
        if (index < 0 || index >= Count || target < 0 || target >= Count)
        {
            return;
        }

        var rows = Copy();
        var moved = rows[index];
        rows.RemoveAt(index);
        rows.Insert(target, moved);
        Commit(rows);
        SelectAt(target);
    }

    public void Remove(int index)
    {
        if (index < 0 || index >= Count)
        {
            return;
        }

        var rows = Copy();
        rows.RemoveAt(index);
        Commit(rows);
    }

    protected override void Show(object? value)
    {
        var next = value as PropertyGridListValue ?? new PropertyGridListValue([]);
        var rebuild = next.Rows.Count != Rows.Count;
        _value = next;
        if (rebuild)
        {
            Rebuild();
            return;
        }

        foreach (var row in Rows)
        {
            foreach (var cell in row.All)
            {
                cell.Field.Refresh();
            }

            Judge(row);
        }
    }

    private AddMenuViewModel? BuildAddMenu()
    {
        if (Columns is [{ Options: { } options }, ..] && options.OfType<RuleKindChoice>().Any())
        {
            return new AddMenuViewModel(
                "Add",
                AddName,
                options
                    .OfType<RuleKindChoice>()
                    .Where(static kind => kind.Type is not null)
                    .Select(kind => (RuleGroups.Of(kind.Type!), kind.Label, (Action)(() => Add(kind))))
            );
        }

        if (Columns is [{ ValueType: var type }, ..] && type == typeof(CutsceneStepKind))
        {
            return new AddMenuViewModel(
                "Add step",
                AddName,
                Enum.GetValues<CutsceneStepKind>()
                    .Select(kind =>
                        (
                            RuleGroups.OfStep(kind),
                            DefinitionFormSchema.Humanize(kind.ToString()),
                            (Action)(() => Add(kind))
                        )
                    )
            );
        }

        return null;
    }

    private void Add(object? kind)
    {
        var rows = Copy();
        rows.Add(new PropertyGridListRow([.. Columns.Select(static column => column.DefaultValue)]));
        if (kind is not null)
        {
            rows[^1].Values[0] = kind;
        }

        Commit(rows);
        SelectAt(Count - 1);
    }

    private List<PropertyGridListRow> Copy() =>
        [.. _value.Rows.Select(static row => new PropertyGridListRow([.. row.Values]))];

    private void Commit(List<PropertyGridListRow> rows)
    {
        if (IsDetached)
        {
            return;
        }

        Write(new PropertyGridListValue(rows));
        // Accepted or not, show what the record holds now.
        Refresh();
    }

    private void SetCell(int row, int column, object? value)
    {
        if (row >= Count)
        {
            return;
        }

        var rows = Copy();
        rows[row].Values[column] = value;
        Binding.Write(new PropertyGridListValue(rows));
        Refresh();
    }

    private void SelectAt(int index) => SelectedRow = index >= 0 && index < Rows.Count ? Rows[index] : null;

    private void Rebuild()
    {
        foreach (var cell in Rows.SelectMany(static row => row.All))
        {
            cell.Field.Detach();
        }

        var selected = SelectedRow?.Index ?? 0;
        var rows = new List<ListRowViewModel>(Count);
        for (var index = 0; index < Count; index++)
        {
            var cells = new List<ListCell>();
            var details = new List<ListCell>();
            for (var column = 0; column < Columns.Count; column++)
            {
                if (Columns[column].ValueType == typeof(LocalizationKey))
                {
                    continue;
                }

                var cell = Cell(index, column);
                var inRow = IsRules || _rowColumns is null || _rowColumns.Contains(Columns[column].Name);
                if (inRow)
                {
                    cells.Add(cell);
                }

                if (!inRow)
                {
                    details.Add(cell);
                }
            }

            var row = new ListRowViewModel(this, index) { Cells = cells, Details = details };
            Judge(row);
            rows.Add(row);
        }

        Rows = rows;
        OnPropertyChanged(nameof(IsRules));
        OnPropertyChanged(nameof(IsCards));
        OnPropertyChanged(nameof(RuleRows));
        OnPropertyChanged(nameof(CardRows));
        OnPropertyChanged(nameof(TableRows));
        SelectAt(Math.Min(selected, rows.Count - 1));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(HasHeader));
    }

    // Some columns show only for some kinds of row, told by the first column.
    private void Judge(ListRowViewModel row)
    {
        var kind = _value.Rows[row.Index].Values is [var first, ..] ? first : null;
        foreach (var cell in row.All)
        {
            cell.Field.IsVisible = cell.Column.VisibleFor?.Invoke(kind) ?? true;
        }
    }

    private ListCell Cell(int row, int column)
    {
        var description = Columns[column];
        var name = FormattableString.Invariant($"{Name} row {row + 1} {description.DisplayName}");
        var binding = new FieldBinding
        {
            Name = name,
            Label = description.DisplayName,
            ValueType = description.ValueType,
            Choices = description.Choices is null ? null : () => Columns[column].Choices!,
            Options = description.Options,
            Columns = description.NestedColumns is null ? null : () => Columns[column].NestedColumns!,
            CanClear = description.CanClear,
            Minimum = description.Minimum is { } minimum ? (decimal)Math.Clamp(minimum, -1e28, 1e28) : null,
            Maximum = description.Maximum is { } maximum ? (decimal)Math.Clamp(maximum, -1e28, 1e28) : null,
            Unit = description.Unit,
            IsAsset = description.IsAsset,
            ColorAlpha = description.ColorAlpha,
            Read = () =>
                row < Count && column < _value.Rows[row].Values.Length
                    ? _value.Rows[row].Values[column]
                    : description.DefaultValue,
            Write = value => SetCell(row, column, value),
        };
        var field = Create(binding, _context);
        field.CellWidth = WidthOf(description);
        field.IsCell = IsTable;
        return new ListCell(column, description, field);
    }

    private static double WidthOf(PropertyGridListColumn column) =>
        column.NestedColumns is not null ? double.NaN
        : column.Choices is not null ? 190
        : column.ValueType == typeof(int) || column.ValueType == typeof(long) ? 70
        : column.ValueType == typeof(bool) ? 80
        : column.ValueType == typeof(string) ? 170
        : 140;
}
