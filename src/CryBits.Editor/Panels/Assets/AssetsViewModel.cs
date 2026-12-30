using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Media.Imaging;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Assets;

/// <summary>One image or sound of the game.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Path">The file, relative to <c>assets/</c>.</param>
public sealed record AssetRow(AssetId Id, string Path)
{
    /// <inheritdoc />
    public override string ToString() => Path;
}

/// <summary>Lists the images and sounds of the game and imports new ones.</summary>
public sealed class AssetsViewModel : EditorModuleViewModel
{
    private readonly EditorAssetImageSource _images;
    private readonly Func<string, AssetUse, Task> _import;
    private readonly ObservableCollection<AssetRow> _rows = [];

    /// <summary>Creates the module.</summary>
    public AssetsViewModel(
        EditorAssetImageSource images,
        Func<string, AssetUse, Task> import,
        Func<AssetId, Task> remove
    )
        : base("assets", "Images and sounds", "Copy images and sounds into the game folder.")
    {
        _images = images;
        _import = import;
        RemoveCommand = new AsyncRelayCommand(
            () => remove(Selected!.Id),
            () => Selected is not null,
            exception => Status = exception.Message
        );
    }

    /// <summary>Removes the selected file when nothing uses it.</summary>
    public AsyncRelayCommand RemoveCommand { get; }

    /// <summary>The files listed in <c>assets.json</c>.</summary>
    public IReadOnlyList<AssetRow> Rows => _rows;

    /// <summary>What the next import is for.</summary>
    public IReadOnlyList<AssetUse> Uses { get; } = Enum.GetValues<AssetUse>();

    /// <summary>What the next import is for.</summary>
    public AssetUse Use
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Whether an import may start: nothing else is reading or writing the folder.</summary>
    public bool CanImport
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    /// <inheritdoc />
    public override bool Handles(DocumentPath path) => path.Kind == DocumentKind.Asset;

    /// <inheritdoc />
    public override void Reveal(DocumentPath path) =>
        Selected = _rows.FirstOrDefault(row => row.Id.Value == path.Id) ?? Selected;

    /// <inheritdoc />
    public override string? NameOf(DocumentPath path) =>
        _rows.FirstOrDefault(row => row.Id.Value == path.Id) is { } row ? Path.GetFileName(row.Path) : null;

    /// <summary>The selected file.</summary>
    public AssetRow? Selected
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                var file = value is null ? null : _images.FileOf(value.Id);
                // A sound has no picture.
                Preview =
                    file is not null
                    && File.Exists(file)
                    && Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg"
                        ? new Bitmap(file)
                        : null;
                RemoveCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>The picture of the selected file, when it is an image.</summary>
    public Bitmap? Preview
    {
        get;
        private set
        {
            var old = field;
            if (SetProperty(ref field, value))
            {
                old?.Dispose();
            }
        }
    }

    /// <summary>Imports one file as <see cref="Use"/>.</summary>
    public Task ImportAsync(string file) => _import(file, Use);

    /// <summary>Lists the files of the opened folder.</summary>
    public void Show(ProjectFolder? folder, IProjectSession session)
    {
        Selected = null;
        _rows.Clear();
        var manifest = folder is null ? null : Path.Combine(folder.Path, "assets.json");
        if (manifest is null || !File.Exists(manifest))
        {
            Status = "Open a game folder to see its images and sounds.";
            return;
        }

        using var document = JsonDocument.Parse(
            File.ReadAllText(manifest),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }
        );
        foreach (var asset in document.RootElement.GetProperty("assets").EnumerateArray())
        {
            _rows.Add(
                new AssetRow(new AssetId(asset.GetProperty("id").GetGuid()), asset.GetProperty("path").GetString()!)
            );
        }

        Status = $"{_rows.Count} files.";
    }
}
