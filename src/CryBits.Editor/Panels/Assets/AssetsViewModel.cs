using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Audio;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Controls;

namespace CryBits.Editor.Panels.Assets;

/// <summary>The Assets module: lists the images and sounds of the game, imports new ones and says where each is used.</summary>
public sealed class AssetsViewModel : EditorModuleViewModel, IDisposable
{
    private readonly EditorAssetImageSource _images;
    private readonly Func<string, AssetUse, Task> _import;
    private readonly PictureCache _pictures = new();
    private AssetRow[] _rows = [];
    private AssetCatalog _catalog = AssetCatalog.Empty;

    /// <summary>Creates the module.</summary>
    public AssetsViewModel(
        EditorAssetImageSource images,
        Func<string, AssetUse, Task> import,
        Func<AssetId, Task> remove,
        IAudioOutput audio
    )
        : base("assets", "Assets", "Copy images and sounds into the game folder.")
    {
        _images = images;
        _import = import;
        Details = new AssetDetails(images, _pictures, audio);
        Browser.Picked += row => Selected = row;
        ImportCommand = new AsyncRelayCommand(
            () => ImportAsync([]),
            () => CanImport,
            exception => Status = exception.Message
        );
        RemoveCommand = new AsyncRelayCommand(
            () => remove(Selected!.Id),
            () => Selected is not null,
            exception => Status = exception.Message
        );
    }

    /// <summary>The folders, filters and files of the middle of the screen.</summary>
    public AssetBrowser Browser { get; } = new();

    /// <summary>The chosen file.</summary>
    public AssetDetails Details { get; }

    /// <summary>Asks for files and copies them into the game folder.</summary>
    public AsyncRelayCommand ImportCommand { get; }

    /// <summary>Removes the selected file when nothing uses it.</summary>
    public AsyncRelayCommand RemoveCommand { get; }

    /// <summary>The files of the game.</summary>
    public IReadOnlyList<AssetRow> Rows => _rows;

    /// <summary>Whether an import may start: nothing else is reading or writing the folder.</summary>
    public bool CanImport
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ImportCommand.RaiseCanExecuteChanged();
            }
        }
    } = true;

    /// <summary>The selected file.</summary>
    public AssetRow? Selected
    {
        get => Browser.Selected;
        set
        {
            Browser.Select(value);
            Details.Show(value, value is not null && _catalog.TryGet(value.Id, out var asset) ? asset : null);
            OnPropertyChanged();
            RemoveCommand.RaiseCanExecuteChanged();
        }
    }

    /// <inheritdoc />
    public override bool Handles(DocumentPath path) => path.Kind == DocumentKind.Asset;

    /// <inheritdoc />
    public override void Reveal(DocumentPath path)
    {
        if (_rows.FirstOrDefault(row => row.Id.Value == path.Id) is { } row)
        {
            Browser.ShowEverything();
            Selected = row;
        }
    }

    /// <inheritdoc />
    public override string? NameOf(DocumentPath path) => _rows.FirstOrDefault(row => row.Id.Value == path.Id)?.Name;

    /// <summary>Asks what the files are for, then copies them into the game folder.</summary>
    /// <param name="files">The files already chosen, such as dropped ones.</param>
    /// <param name="folder">The folder that suggests what they are for; the one shown when left out.</param>
    public async Task ImportAsync(IReadOnlyList<string> files, string? folder = null)
    {
        if (Dialogs is null)
        {
            return;
        }

        var dialog = new ImportAssetsDialog(
            folder ?? Browser.SelectedFolder?.Name,
            _rows.Select(static row => row.Path)
        )
        {
            Title = "Import assets",
            PrimaryText = "Import",
        };
        dialog.Add(files);
        foreach (var (file, use) in await Dialogs.ShowAsync(dialog).ConfigureAwait(true) ?? [])
        {
            await _import(file, use).ConfigureAwait(true);
        }
    }

    /// <summary>Lists the files of the opened folder.</summary>
    public void Show(ProjectFolder? folder, IProjectSession session)
    {
        var chosen = Selected?.Id;
        var draft = folder is not null && session.TryGetDraftSnapshot(out var snapshot) ? snapshot : null;
        _catalog = draft?.Assets ?? AssetCatalog.Empty;
        _rows =
        [
            .. _catalog
                .Items.Select(Row)
                .OfType<AssetRow>()
                .OrderBy(static row => row.Name, StringComparer.OrdinalIgnoreCase),
        ];
        Details.Used.Load(draft);
        Browser.Load(_rows);
        Selected = _rows.FirstOrDefault(row => row.Id == chosen);
        Status = draft is null
            ? "Open a game folder to see its assets."
            : FormattableString.Invariant($"{_rows.Length} files.");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Details.Player.Stop();
        _pictures.Dispose();
    }

    private AssetRow? Row(AssetDescriptor asset) =>
        _images.PathOf(asset.Id) is { } path
            ? new AssetRow(asset.Id, path)
            {
                Kind = asset.Kind,
                Thumbnail = AssetRow.ThumbnailOf(asset, _pictures.Get(_images.FileOf(asset.Id))),
            }
            : null;
}
