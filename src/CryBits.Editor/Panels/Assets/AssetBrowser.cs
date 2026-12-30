namespace CryBits.Editor.Panels.Assets;

/// <summary>A group of files in the list on the left.</summary>
/// <param name="Name">What the maker reads.</param>
/// <param name="Count">How many files it holds.</param>
public sealed record AssetFolder(string Name, int Count)
{
    /// <summary>The entry that shows everything.</summary>
    public const string All = "All assets";

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>What the middle of the screen shows: one folder, one kind of file and a search.</summary>
public sealed class AssetBrowser : ViewModelBase
{
    private AssetRow[] _rows = [];
    private string _folder = AssetFolder.All;

    /// <summary>Raised when the maker picks a file.</summary>
    internal event Action<AssetRow>? Picked;

    /// <summary>The folders that hold files.</summary>
    public IReadOnlyList<AssetFolder> Folders { get; private set; } = [];

    /// <summary>The folder shown.</summary>
    public AssetFolder? SelectedFolder
    {
        get => Folders.FirstOrDefault(folder => folder.Name == _folder);
        set
        {
            // A list being refilled reports no selection for a moment.
            if (value is not null && value.Name != _folder)
            {
                _folder = value.Name;
                Filter();
            }
        }
    }

    /// <summary>Text the file names must hold.</summary>
    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                Filter();
            }
        }
    } = string.Empty;

    /// <summary>The kinds the filter offers.</summary>
    public IReadOnlyList<string> Kinds { get; } = ["All", "Images", "Sounds"];

    /// <summary>The kind of file shown.</summary>
    public string Kind
    {
        get;
        set
        {
            if (value is not null && SetProperty(ref field, value))
            {
                Filter();
            }
        }
    } = "All";

    /// <summary>The ways to lay the files out.</summary>
    public IReadOnlyList<string> Layouts { get; } = ["Grid", "List"];

    /// <summary>How the files are laid out.</summary>
    public string Layout
    {
        get;
        set
        {
            if (value is not null && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsList));
            }
        }
    } = "Grid";

    /// <summary>Whether the files show one a line.</summary>
    public bool IsList => Layout == "List";

    /// <summary>The pictures shown.</summary>
    public IReadOnlyList<AssetRow> Images { get; private set; } = [];

    /// <summary>The sounds and music shown.</summary>
    public IReadOnlyList<AssetRow> Sounds { get; private set; } = [];

    /// <summary>The chosen file.</summary>
    public AssetRow? Selected { get; private set; }

    /// <summary>The chosen picture.</summary>
    public AssetRow? SelectedImage
    {
        get => Selected is { IsSound: false } ? Selected : null;
        set => Pick(value);
    }

    /// <summary>The chosen sound.</summary>
    public AssetRow? SelectedSound
    {
        get => Selected is { IsSound: true } ? Selected : null;
        set => Pick(value);
    }

    /// <summary>Whether there are pictures to head.</summary>
    public bool HasImages => Images.Count > 0;

    /// <summary>Whether there are sounds to head.</summary>
    public bool HasSounds => Sounds.Count > 0;

    /// <summary>Why the middle is empty, when it is.</summary>
    public bool IsEmpty => !HasImages && !HasSounds;

    internal void Load(AssetRow[] rows)
    {
        _rows = rows;
        Folders =
        [
            new AssetFolder(AssetFolder.All, rows.Length),
            .. rows.GroupBy(static row => row.Folder)
                .OrderBy(static group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(static group => new AssetFolder(group.Key, group.Count())),
        ];
        if (Folders.All(folder => folder.Name != _folder))
        {
            _folder = AssetFolder.All;
        }

        OnPropertyChanged(nameof(Folders));
        Filter();
    }

    internal void Select(AssetRow? row)
    {
        Selected = row;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(SelectedImage));
        OnPropertyChanged(nameof(SelectedSound));
    }

    // A revealed file must not stay hidden behind the filters.
    internal void ShowEverything()
    {
        _folder = AssetFolder.All;
        Kind = "All";
        Search = string.Empty;
        Filter();
    }

    private void Pick(AssetRow? row)
    {
        if (row is not null && !ReferenceEquals(row, Selected))
        {
            Picked?.Invoke(row);
        }
    }

    private void Filter()
    {
        AssetRow[] shown =
        [
            .. _rows.Where(row =>
                (_folder == AssetFolder.All || row.Folder == _folder)
                && row.Name.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase)
                && (Kind == "All" || Kind == "Sounds" == row.IsSound)
            ),
        ];
        Images = [.. shown.Where(static row => !row.IsSound)];
        Sounds = [.. shown.Where(static row => row.IsSound)];
        OnPropertyChanged(nameof(SelectedFolder));
        OnPropertyChanged(nameof(Images));
        OnPropertyChanged(nameof(Sounds));
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(HasSounds));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(SelectedImage));
        OnPropertyChanged(nameof(SelectedSound));
    }
}
