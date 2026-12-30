using System.Globalization;
using System.Windows.Input;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Panels.Start;

/// <summary>One project on the start screen.</summary>
/// <param name="Path">The folder.</param>
/// <param name="Name">The folder's name.</param>
/// <param name="Opened">When it was last opened, in words.</param>
/// <param name="IsMissing">Whether the folder is no longer there.</param>
/// <param name="AutomationName">The name of the row, unique in the list.</param>
public sealed record RecentProjectRow(string Path, string Name, string Opened, bool IsMissing, string AutomationName)
{
    /// <summary>Picks where the folder went, and opens it there.</summary>
    public ICommand? Locate { get; init; }

    /// <summary>Takes the project off the list. Its files are not touched.</summary>
    public ICommand? Remove { get; init; }

    /// <summary>Whether the folder is there.</summary>
    public bool IsFound => !IsMissing;

    /// <summary>The name of the row's Locate button.</summary>
    public string LocateName => $"Locate {AutomationName}";

    /// <summary>The name of the row's Remove button.</summary>
    public string RemoveName => $"Remove {AutomationName}";
}

/// <summary>The body of the start screen on the first run, when there is nothing to list.</summary>
/// <param name="Start">The start screen.</param>
public sealed record FirstRunBody(StartViewModel Start);

/// <summary>The body of the start screen once projects were opened.</summary>
/// <param name="Start">The start screen.</param>
public sealed record RecentBody(StartViewModel Start);

/// <summary>The screen shown while no project is open: create one, or open one opened before.</summary>
public sealed class StartViewModel : ViewModelBase
{
    private readonly EditorViewModel _editor;
    private readonly IEditorDialogs _dialogs;
    private readonly EditorShellOptions _options;
    private readonly FirstRunBody _firstRun;
    private readonly RecentBody _list;
    private IReadOnlyList<RecentProject> _recent;
    private IReadOnlyList<RecentProjectRow> _rows = [];

    internal StartViewModel(EditorViewModel editor, IEditorDialogs dialogs, EditorShellOptions options)
    {
        _editor = editor;
        _dialogs = dialogs;
        _options = options;
        _firstRun = new(this);
        _list = new(this);
        _recent = RecentProjects.Load(options.RecentProjectsFile);
        OpenLastProject = EditorPreferences.Load(options.PreferencesFile).OpenLastProject;
        NewProjectCommand = new AsyncRelayCommand(editor.AskNewProjectAsync, () => !editor.IsBusy, Fault);
        OpenFolderCommand = new AsyncRelayCommand(OpenFolderAsync, () => !editor.IsBusy, Fault);
        OpenCommand = new AsyncRelayCommand(OpenSelectedAsync, () => !editor.IsBusy, Fault);
        Refresh();
    }

    /// <summary>Asks for a name, place and template, and creates the project.</summary>
    public AsyncRelayCommand NewProjectCommand { get; }

    /// <summary>Picks a folder and opens the project in it.</summary>
    public AsyncRelayCommand OpenFolderCommand { get; }

    /// <summary>Opens the selected project.</summary>
    public AsyncRelayCommand OpenCommand { get; }

    /// <summary>What the card shows. Only one body exists, so no two controls share a name.</summary>
    public object Body => IsFirstRun ? _firstRun : _list;

    /// <summary>Whether this is the first run: there is nothing to list.</summary>
    public bool IsFirstRun => _recent.Count == 0;

    /// <summary>The projects that match <see cref="Search"/>, the last opened first.</summary>
    public IReadOnlyList<RecentProjectRow> Projects
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>The highlighted project.</summary>
    public RecentProjectRow? Selected
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Narrows the list by name or path.</summary>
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

    /// <summary>Whether starting the editor opens the last project.</summary>
    public bool OpenLastProject
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                (EditorPreferences.Load(_options.PreferencesFile) with { OpenLastProject = value }).Save(
                    _options.PreferencesFile
                );
            }
        }
    }

    /// <summary>Why the last project could not be opened, or <see langword="null"/>.</summary>
    public string? Error
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    /// <summary>Whether there is an <see cref="Error"/> to show.</summary>
    public bool HasError => Error is not null;

    /// <summary>The project to open when the editor starts, or <see langword="null"/> for none.</summary>
    internal string? ProjectToReopen =>
        OpenLastProject && _recent.Count > 0 && Directory.Exists(_recent[0].Path) ? _recent[0].Path : null;

    /// <summary>Moves the selection up or down the list.</summary>
    public void Move(int step)
    {
        if (Projects.Count == 0)
        {
            return;
        }

        var index = Selected is null ? -1 : Projects.ToList().IndexOf(Selected);
        Selected = Projects[Math.Clamp(index + step, 0, Projects.Count - 1)];
    }

    /// <summary>Looks at the folders again, and clears what belonged to the last visit.</summary>
    internal void Refresh()
    {
        var names = _recent.CountBy(static item => NameOf(item.Path)).ToDictionary();
        _rows =
        [
            .. _recent.Select(item =>
            {
                var name = NameOf(item.Path);
                var row = new RecentProjectRow(
                    item.Path,
                    name,
                    When(item.Opened, DateTime.Now),
                    !Directory.Exists(item.Path),
                    names[name] > 1 ? $"{name} ({item.Path})" : name
                );
                return row with
                {
                    Locate = new AsyncRelayCommand(() => LocateAsync(row), () => !_editor.IsBusy, Fault),
                    Remove = new RelayCommand(() => Forget(row)),
                };
            }),
        ];
        Search = string.Empty;
        Filter();
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(IsFirstRun));
    }

    /// <summary>Puts a project at the head of the list.</summary>
    internal void Remember(string path)
    {
        _recent = RecentProjects.Add(_options.RecentProjectsFile, _recent, path, DateTime.Now);
        Refresh();
    }

    internal void RaiseStates()
    {
        NewProjectCommand.RaiseCanExecuteChanged();
        OpenFolderCommand.RaiseCanExecuteChanged();
        OpenCommand.RaiseCanExecuteChanged();
    }

    /// <summary>When a project was opened, as the list says it.</summary>
    internal static string When(DateTime opened, DateTime now) =>
        (now.Date - opened.Date).Days switch
        {
            <= 0 => string.Create(CultureInfo.InvariantCulture, $"Today, {opened:HH:mm}"),
            1 => "Yesterday",
            _ => opened.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
        };

    private static string NameOf(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path));

    private void Filter()
    {
        Projects = [.. _rows.Where(row => row.Path.Contains(Search, StringComparison.OrdinalIgnoreCase))];
        Selected = Projects.Count > 0 ? Projects[0] : null;
    }

    private async Task OpenSelectedAsync()
    {
        if (Selected is { IsMissing: false } row)
        {
            await _editor.OpenProjectAsync(row.Path).ConfigureAwait(true);
        }
    }

    private async Task OpenFolderAsync()
    {
        if (await _dialogs.PickFolderAsync("Open project folder").ConfigureAwait(true) is { } folder)
        {
            await _editor.OpenProjectAsync(folder).ConfigureAwait(true);
        }
    }

    private async Task LocateAsync(RecentProjectRow row)
    {
        if (
            await _dialogs.PickFolderAsync($"Where is {row.Name} now?").ConfigureAwait(true) is { } folder
            && await _editor.OpenProjectAsync(folder).ConfigureAwait(true)
            && Path.GetFullPath(folder) != row.Path
        )
        {
            Forget(row);
        }
    }

    private void Forget(RecentProjectRow row)
    {
        _recent = RecentProjects.Remove(_options.RecentProjectsFile, _recent, row.Path);
        Refresh();
    }

    private void Fault(Exception exception) => Error = exception.Message;
}
