using System.Windows.Input;
using Nox.Avalonia;

namespace CryBits.Editor.Ui.Dialogs;

/// <summary>One recent game folder.</summary>
public sealed record RecentProjectRow(string Path, string Name, string Opened);

/// <summary>Search the recent games, or browse for another.</summary>
public sealed class OpenProjectDialog : EditorDialog<string?>
{
    private readonly IEditorDialogs _dialogs;
    private readonly IReadOnlyList<RecentProjectRow> _all;
    private string? _browsed;

    /// <summary>Creates the dialog.</summary>
    /// <param name="dialogs">Picks a folder.</param>
    /// <param name="recent">The folders opened last, newest first.</param>
    public OpenProjectDialog(IEditorDialogs dialogs, IEnumerable<string> recent)
    {
        _dialogs = dialogs;
        _all = [.. recent.Select(Row)];
        Projects = _all;
        Selected = _all.Count > 0 ? _all[0] : null;
        BrowseCommand = new AsyncRelayCommand(BrowseAsync);
    }

    /// <summary>The recent folders that match <see cref="Search"/>.</summary>
    public IReadOnlyList<RecentProjectRow> Projects
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The highlighted folder.</summary>
    public RecentProjectRow? Selected
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanAccept));
            }
        }
    }

    /// <summary>Narrows the list by name or path.</summary>
    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                Projects = [.. _all.Where(row => row.Path.Contains(field, StringComparison.OrdinalIgnoreCase))];
                Selected = Projects.Count > 0 ? Projects[0] : null;
            }
        }
    } = string.Empty;

    /// <summary>Opens the folder picker and, on a choice, accepts it.</summary>
    public ICommand BrowseCommand { get; }

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Selected is not null || _browsed is not null;

    /// <inheritdoc />
    public override string? Cancelled => null;

    /// <inheritdoc />
    public override string? Accepted => _browsed ?? Selected?.Path;

    private async Task BrowseAsync()
    {
        if (await _dialogs.PickFolderAsync("Open project folder").ConfigureAwait(true) is { } folder)
        {
            _browsed = folder;
            Choose(DialogResult.Primary);
        }
    }

    private static RecentProjectRow Row(string path)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        var opened = Directory.Exists(path) ? Ago(Directory.GetLastWriteTime(path)) : "missing";
        return new RecentProjectRow(path, name, opened);
    }

    private static string Ago(DateTime changed) =>
        (DateTime.Today - changed.Date).Days switch
        {
            <= 0 => "today",
            1 => "yesterday",
            var days => FormattableString.Invariant($"{days} days ago"),
        };
}
