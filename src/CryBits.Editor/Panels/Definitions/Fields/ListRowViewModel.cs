namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed class ListRowViewModel : ViewModelBase
{
    private readonly ListFieldViewModel _list;

    public ListRowViewModel(ListFieldViewModel list, int index)
    {
        Index = index;
        _list = list;
        MoveUpCommand = new RelayCommand(() => list.Move(index, -1), () => index > 0);
        MoveDownCommand = new RelayCommand(() => list.Move(index, 1), () => index < list.Count - 1);
        RemoveCommand = new RelayCommand(() => list.Remove(index));
        SelectCommand = new RelayCommand(() => list.SelectedRow = this);
        PickTileCommand = new AsyncRelayCommand(() => list.PickTileAsync(index));
        PickName = $"Pick {list.Name} row {index + 1} on map";
        UpName = $"Move {list.Name} row {index + 1} up";
        DownName = $"Move {list.Name} row {index + 1} down";
        RemoveName = $"Remove {list.Name} row {index + 1}";
        SelectName = $"Select {list.Name} row {index + 1}";
    }

    public int Index { get; }

    public bool ShowsActions => !_list.ActionsElsewhere;

    public int Number => Index + 1;

    /// <summary>The cells shown in the row.</summary>
    public required IReadOnlyList<ListCell> Cells { get; init; }

    /// <summary>The cells shown side by side.</summary>
    public IEnumerable<ListCell> Inline => Cells.Where(static cell => !cell.Column.IsGroup);

    /// <summary>The nested lists of a group, shown under the row's other cells.</summary>
    public IEnumerable<ListCell> Groups => Cells.Where(static cell => cell.Column.IsGroup);

    /// <summary>The cells a table shows below itself for the selected row.</summary>
    public IReadOnlyList<ListCell> Details { get; init; } = [];

    /// <summary>The details as laid out: a group's nested list comes after the row's own values.</summary>
    public IEnumerable<ListCell> LaidOutDetails => Details.OrderBy(static cell => cell.Column.IsGroup);

    public IEnumerable<ListCell> All => Cells.Concat(Details);

    /// <summary>The cell holding the tile column, when this row names a map cell.</summary>
    public ListCell? TileCell => All.FirstOrDefault(static cell => TileColumns.IsX(cell.Column.Name));

    public AsyncRelayCommand PickTileCommand { get; }

    public string PickName { get; }

    public RelayCommand MoveUpCommand { get; }

    public RelayCommand MoveDownCommand { get; }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand SelectCommand { get; }

    public string UpName { get; }

    public string DownName { get; }

    public string RemoveName { get; }

    public string SelectName { get; }

    /// <summary>The height of the table row, which its actions beside the table take over.</summary>
    public double Height
    {
        get;
        private set => SetProperty(ref field, value);
    } = double.NaN;

    public Action<double> ReportRow => height => Height = height;

    public bool IsSelected
    {
        get;
        set => SetProperty(ref field, value);
    }
}
