using CryBits.Content.Pipeline.Session;
using Avalonia.Media.Imaging;
using CryBits.Core.Ids;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using System.Collections.ObjectModel;
using System.Text.Json;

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
    private readonly Func<string, Content.Pipeline.Folders.AssetUse, Task> _import;
    private readonly ObservableCollection<AssetRow> _rows = [];
    private AssetRow? _selected;
    private Bitmap? _preview;
    private Content.Pipeline.Folders.AssetUse _use;
    private bool _canImport = true;

    /// <summary>Creates the module.</summary>
    public AssetsViewModel(
        EditorAssetImageSource images,
        Func<string, Content.Pipeline.Folders.AssetUse, Task> import,
        Func<AssetId, Task> remove)
        : base("assets", "Images and sounds", "Copy images and sounds into the game folder.")
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(import);
        _images = images;
        _import = import;
        RemoveCommand = new AsyncRelayCommand(
            () => remove(Selected!.Id),
            () => Selected is not null,
            exception => Status = exception.Message);
    }

    /// <summary>Removes the selected file when nothing uses it.</summary>
    public AsyncRelayCommand RemoveCommand { get; }

    /// <summary>The files listed in <c>assets.json</c>.</summary>
    public IReadOnlyList<AssetRow> Rows => _rows;

    /// <summary>What the next import is for.</summary>
    public IReadOnlyList<Content.Pipeline.Folders.AssetUse> Uses { get; } = Enum.GetValues<Content.Pipeline.Folders.AssetUse>();

    /// <summary>What the next import is for.</summary>
    public Content.Pipeline.Folders.AssetUse Use
    {
        get => _use;
        set => SetProperty(ref _use, value);
    }

    /// <summary>Whether an import may start: nothing else is reading or writing the folder.</summary>
    public bool CanImport
    {
        get => _canImport;
        set => SetProperty(ref _canImport, value);
    }

    /// <summary>The selected file.</summary>
    public AssetRow? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                var file = value is null ? null : _images.FileOf(value.Id);
                // A sound has no picture.
                Preview = file is not null && File.Exists(file) &&
                    System.IO.Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg"
                        ? new Bitmap(file)
                        : null;
                RemoveCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>The picture of the selected file, when it is an image.</summary>
    public Bitmap? Preview
    {
        get => _preview;
        private set
        {
            var old = _preview;
            if (SetProperty(ref _preview, value))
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
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        foreach (var asset in document.RootElement.GetProperty("assets").EnumerateArray())
        {
            _rows.Add(new AssetRow(new AssetId(asset.GetProperty("id").GetGuid()), asset.GetProperty("path").GetString()!));
        }

        Status = $"{_rows.Count} files.";
    }
}
