using System.Windows.Input;

namespace CryBits.Editor.Ui.Dialogs;

/// <summary>What a new game folder starts from.</summary>
public sealed record ProjectTemplate(string Name, bool Starter)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>The answer of the New project dialog.</summary>
public sealed record NewProjectRequest(string Folder, bool Starter);

/// <summary>The name, place and template of a new game.</summary>
public sealed class NewProjectDialog : EditorDialog<NewProjectRequest?>
{
    private readonly IEditorDialogs _dialogs;

    /// <summary>Creates the dialog.</summary>
    /// <param name="dialogs">Picks the folder.</param>
    public NewProjectDialog(IEditorDialogs dialogs)
    {
        _dialogs = dialogs;
        BrowseCommand = new AsyncRelayCommand(BrowseAsync);
    }

    /// <summary>The templates offered.</summary>
    public IReadOnlyList<ProjectTemplate> Templates { get; } =
    [new("One example item", Starter: true), new("Empty", Starter: false)];

    /// <summary>The chosen template.</summary>
    public ProjectTemplate Template
    {
        get;
        set => SetProperty(ref field, value);
    } = new("One example item", Starter: true);

    /// <summary>The folder the game is written into.</summary>
    public string Folder
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(Name));
                OnPropertyChanged(nameof(CanAccept));
            }
        }
    } = string.Empty;

    /// <summary>The name of the game, which is the folder's.</summary>
    public string Name => Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder));

    /// <summary>Opens the folder picker.</summary>
    public ICommand BrowseCommand { get; }

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Folder.Trim().Length > 0;

    /// <inheritdoc />
    public override NewProjectRequest? Cancelled => null;

    /// <inheritdoc />
    public override NewProjectRequest? Accepted => CanAccept ? new(Folder.Trim(), Template.Starter) : null;

    private async Task BrowseAsync()
    {
        if (await _dialogs.PickFolderAsync("New project: choose an empty folder").ConfigureAwait(true) is { } folder)
        {
            Folder = folder;
        }
    }
}
