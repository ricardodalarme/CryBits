namespace CryBits.Editor.Panels.Localization;

/// <summary>The keys of the selected locale, searched and filtered.</summary>
public sealed class KeyTableViewModel : ViewModelBase
{
    private readonly Action<LocalizationEntryRow> _select;
    private IReadOnlyList<LocalizationEntryRow> _all = [];
    private LocalizationEntryRow? _selected;
    private KeyFilterKind _kind;

    internal KeyTableViewModel(Action<LocalizationEntryRow> select)
    {
        _select = select;
        Filters = MakeFilters();
        ShowMissingCommand = new RelayCommand(() => Show(KeyFilterKind.Missing));
        ShowPlaceholdersCommand = new RelayCommand(() => Show(KeyFilterKind.Placeholders));
    }

    /// <summary>The rows that match the search and the filter.</summary>
    public IReadOnlyList<LocalizationEntryRow> Rows
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>The highlighted row.</summary>
    public LocalizationEntryRow? Selected
    {
        get => _selected;
        set
        {
            // A list box reports no selection when its rows change; that is not a choice of the author.
            if (value is not null && !Equals(value, _selected))
            {
                _select(value);
            }
        }
    }

    /// <summary>Finds keys by name or text.</summary>
    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                Refresh();
            }
        }
    } = string.Empty;

    /// <summary>The segments of the filter.</summary>
    public IReadOnlyList<KeyFilter> Filters
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The chosen segment.</summary>
    public KeyFilter? Filter
    {
        get => Filters.FirstOrDefault(filter => filter.Kind == _kind);
        set
        {
            if (value is not null)
            {
                Show(value.Kind);
            }
        }
    }

    /// <summary>How many keys the locale does not translate.</summary>
    public int MissingCount => Count(KeyFilterKind.Missing);

    /// <summary>How many translations have other placeholders than the fallback.</summary>
    public int PlaceholderCount => Count(KeyFilterKind.Placeholders);

    /// <summary>The name of the value column.</summary>
    public string ValueHeader
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Value";

    /// <summary>Shows the missing keys.</summary>
    public RelayCommand ShowMissingCommand { get; }

    /// <summary>Shows the translations with placeholder problems.</summary>
    public RelayCommand ShowPlaceholdersCommand { get; }

    /// <summary>The first missing row after a key, going round.</summary>
    internal LocalizationEntryRow? NextMissing(string after) =>
        _all.FirstOrDefault(row => row.IsMissing && string.CompareOrdinal(row.KeyText, after) > 0)
        ?? _all.FirstOrDefault(row => row.IsMissing && row.KeyText != after);

    internal void Load(IReadOnlyList<LocalizationEntryRow> rows, string locale)
    {
        _all = rows;
        ValueHeader = $"Value ({locale})";
        Filters = MakeFilters();
        OnPropertyChanged(nameof(Filter));
        OnPropertyChanged(nameof(MissingCount));
        OnPropertyChanged(nameof(PlaceholderCount));
        Refresh();
    }

    /// <summary>Highlights a row. A row the filter hides stays selected without being listed.</summary>
    internal void Highlight(LocalizationEntryRow? row)
    {
        _selected = row;
        OnPropertyChanged(nameof(Selected));
    }

    internal void Unfilter()
    {
        Search = string.Empty;
        Show(KeyFilterKind.All);
    }

    private void Show(KeyFilterKind kind)
    {
        if (_kind != kind)
        {
            _kind = kind;
            OnPropertyChanged(nameof(Filter));
            Refresh();
        }
    }

    private void Refresh()
    {
        var search = Search.Trim();
        Rows =
        [
            .. _all.Where(row =>
                Matches(row, _kind)
                && (
                    search.Length == 0
                    || row.KeyText.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || row.DisplayValue.Contains(search, StringComparison.OrdinalIgnoreCase)
                )
            ),
        ];
        OnPropertyChanged(nameof(Selected));
    }

    private int Count(KeyFilterKind kind) => _all.Count(row => Matches(row, kind));

    private KeyFilter[] MakeFilters() =>
        [new(KeyFilterKind.All, _all.Count), new(KeyFilterKind.Missing, Count(KeyFilterKind.Missing))];

    private static bool Matches(LocalizationEntryRow row, KeyFilterKind kind) =>
        kind switch
        {
            KeyFilterKind.Missing => row.IsMissing,
            KeyFilterKind.Placeholders => row.HasPlaceholderProblem,
            _ => true,
        };
}
