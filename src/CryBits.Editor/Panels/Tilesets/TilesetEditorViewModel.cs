using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Folders;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>One entry in the tileset list.</summary>
/// <param name="Id">The tileset identity.</param>
/// <param name="Label">The display label.</param>
public sealed record TilesetListEntry(Guid Id, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>One tile in the atlas preview grid.</summary>
/// <param name="Index">The tile index.</param>
/// <param name="X">The source X coordinate.</param>
/// <param name="Y">The source Y coordinate.</param>
/// <param name="Width">The source width.</param>
/// <param name="Height">The source height.</param>
public sealed record AtlasTileRow(int Index, int X, int Y, int Width, int Height)
{
    /// <inheritdoc />
    public override string ToString() =>
        FormattableString.Invariant($"#{Index} · {X},{Y} · {Width}×{Height}");
}

/// <summary>
/// The Tilesets module: image import, atlas preview, tile-grid authoring, and asset usage.
/// </summary>
/// <remarks>
/// <para>
/// Import derives an <see cref="AssetId"/> from the payload bytes, captures the page dimensions and the
/// authored pivot, and registers the bytes in the editor payload store so a later publish can stream
/// them. It never uses a file path as identity and never assigns <see cref="AssetId.Empty"/>.
/// </para>
/// <para>
/// The W2-G workspace edit vocabulary has no asset-manifest edit. An imported descriptor therefore stays
/// a read-only preview: the payload can be uploaded before publish, but the manifest entry itself
/// cannot be staged until the content workspace gains an asset edit. The module surfaces that gap
/// explicitly instead of keeping a shadow manifest. Tileset definitions are different: they are regular
/// definition documents, so a tile-grid change is staged as <c>UpdateDefinitionEdit</c> and participates
/// in undo/redo and the publish replay.
/// </para>
/// </remarks>
public sealed class TilesetEditorViewModel : EditorModuleViewModel, IDisposable
{
    private readonly EditorAssetImageSource _images;
    private readonly ObservableCollection<TilesetListEntry> _tilesets = [];
    private readonly ObservableCollection<AtlasTileRow> _atlasTiles = [];
    private readonly ObservableCollection<AssetUsage> _usages = [];
    private readonly ObservableCollection<AssetUsageKind> _usageKinds = [];
    private readonly ObservableCollection<AssetChoice> _assets = [];

    private IEditorWorkspaceSession? _session;
    private ContentSnapshot? _draft;
    private AssetUsageIndex _usageIndex = AssetUsageIndex.Build(ContentSnapshot.Empty);
    private TilesetListEntry? _selectedTileset;
    private AssetChoice? _selectedAsset;
    private ImmutableArray<TilesetTile> _pendingTiles = [];
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private ImageSize _pageSize = ImageSize.Empty;
    private Bitmap? _pageBitmap;
    private string _previewStatus = "Select an asset or a tileset to preview its page.";
    private int _tileWidth = 32;
    private int _tileHeight = 32;
    private bool _disposed;
    private AssetChoice? _newImage;
    private string _newName = string.Empty;

    /// <summary>Creates the module.</summary>
    public TilesetEditorViewModel(EditorAssetImageSource images)
        : base(
            "tilesets",
            "Tilesets",
            "Cut images into tiles and see where each asset is used.")
    {
        ArgumentNullException.ThrowIfNull(images);
        _images = images;

        GenerateGridCommand = new RelayCommand(GenerateGrid, () => _pageSize.Width > 0 && _pageSize.Height > 0);
        ApplyGridCommand = new RelayCommand(ApplyGrid, () => _session is not null && SelectedTileset is not null && _pendingTiles.Length > 0);
        RemoveAssetCommand = new RelayCommand(RemoveSelectedAsset, () => SelectedAsset is not null);
        NewTilesetCommand = new RelayCommand(() => CreateTileset(), () => _session is not null);
        DeleteTilesetCommand = new RelayCommand(DeleteTileset, () => _session is not null && SelectedTileset is not null);
    }

    /// <summary>Raised when the module's atlas diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>Raised after the module staged a typed edit, so the shell can start validation.</summary>
    public event EventHandler? EditStaged;

    /// <summary>The tilesets in the draft.</summary>
    public IReadOnlyList<TilesetListEntry> Tilesets => _tilesets;

    /// <summary>The draft assets plus imported candidates, for the usage view.</summary>
    public IReadOnlyList<AssetChoice> Assets => _assets;

    /// <summary>The atlas tile rows of the selected tileset or pending grid.</summary>
    public IReadOnlyList<AtlasTileRow> AtlasTiles => _atlasTiles;

    /// <summary>The references to the selected asset.</summary>
    public IReadOnlyList<AssetUsage> Usages => _usages;

    /// <summary>The reference kinds found for the selected asset.</summary>
    public IReadOnlyList<AssetUsageKind> UsageKinds => _usageKinds;

    /// <summary>The atlas diagnostics of the selected tileset.</summary>
    public IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>The tile width used by the grid builder.</summary>
    public int TileWidth
    {
        get => _tileWidth;
        set => SetProperty(ref _tileWidth, value);
    }

    /// <summary>The tile height used by the grid builder.</summary>
    public int TileHeight
    {
        get => _tileHeight;
        set => SetProperty(ref _tileHeight, value);
    }

    /// <summary>The selected tileset, or <see langword="null"/> when none is selected.</summary>
    public TilesetListEntry? SelectedTileset
    {
        get => _selectedTileset;
        set
        {
            if (SetProperty(ref _selectedTileset, value))
            {
                ReloadAtlas();
                RaiseCommandStates();
            }
        }
    }

    /// <summary>The selected asset for the usage view.</summary>
    public AssetChoice? SelectedAsset
    {
        get => _selectedAsset;
        set
        {
            if (SetProperty(ref _selectedAsset, value))
            {
                RefreshUsages();
                RefreshPage();
                RaiseCommandStates();
            }
        }
    }

    /// <summary>The imported page size of the selected tileset or asset.</summary>
    public ImageSize PageSize
    {
        get => _pageSize;
        private set => SetProperty(ref _pageSize, value);
    }

    /// <summary>The preview bitmap, or <see langword="null"/> when the payload is not held locally.</summary>
    public Bitmap? PageBitmap
    {
        get => _pageBitmap;
        private set => SetProperty(ref _pageBitmap, value);
    }

    /// <summary>Explains the atlas preview state, including why a page cannot be shown.</summary>
    public string PreviewStatus
    {
        get => _previewStatus;
        private set => SetProperty(ref _previewStatus, value);
    }

    /// <summary>The command that derives a tile grid from the page size.</summary>
    public RelayCommand GenerateGridCommand { get; }

    /// <summary>The command that stages the pending tile grid on the selected tileset.</summary>
    public RelayCommand ApplyGridCommand { get; }

    /// <summary>The command that makes a tileset from <see cref="NewImage"/>.</summary>
    public RelayCommand NewTilesetCommand { get; }

    /// <summary>The command that removes the selected tileset.</summary>
    public RelayCommand DeleteTilesetCommand { get; }

    /// <summary>The images a tileset can be cut from.</summary>
    public IReadOnlyList<AssetChoice> Images { get; private set; } = [];

    /// <summary>The image of the tileset to create.</summary>
    public AssetChoice? NewImage
    {
        get => _newImage;
        set => SetProperty(ref _newImage, value);
    }

    /// <summary>The name of the tileset to create.</summary>
    public string NewName
    {
        get => _newName;
        set => SetProperty(ref _newName, value ?? string.Empty);
    }

    /// <summary>Makes a tileset from the chosen image, cut into tiles of the game's tile size.</summary>
    /// <returns><see langword="true"/> when the tileset was created.</returns>
    public bool CreateTileset()
    {
        if (_session is null || _draft is null)
        {
            Status = "Open a project before creating a tileset.";
            return false;
        }

        if (NewName.Trim().Length == 0 || NewImage is not { } image)
        {
            Status = "Type a name and pick an image. Images are imported under Images and sounds.";
            return false;
        }

        var size = _draft.Rules.TileSize;
        var tiles = TileGridBuilder.Build(image.Size, size, size);
        if (tiles.Length == 0)
        {
            Status = FormattableString.Invariant($"The image is smaller than one {size}x{size} tile.");
            return false;
        }

        var (name, text) = GameText.Write(_draft.Localization, default, NewName, "tileset", "name");
        var tileset = new TilesetDefinition
        {
            Id = ContentId<TilesetDefinition>.New(),
            Name = name,
            Texture = image.Id,
            TileWidth = size,
            TileHeight = size,
            Tiles = tiles,
        };

        _session.ApplyAll([text!, new AddDefinitionEdit<TilesetDefinition>(tileset)]);
        SelectedTileset = _tilesets.FirstOrDefault(entry => entry.Id == tileset.Id.Value);
        NewName = string.Empty;
        Status = FormattableString.Invariant($"Tileset created with {tiles.Length} tiles. Paint with it on a map.");
        EditStaged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Removes the selected tileset. Maps that painted with its image keep their tiles.</summary>
    public void DeleteTileset()
    {
        if (_session is null || SelectedTileset is not { } selection)
        {
            return;
        }

        _session.Apply(new RemoveDefinitionEdit<TilesetDefinition>(new ContentId<TilesetDefinition>(selection.Id)));
        Status = FormattableString.Invariant($"Removed the tileset {selection.Label}.");
        EditStaged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The command that evaluates asset removal.</summary>
    public RelayCommand RemoveAssetCommand { get; }

    /// <summary>Attaches a workspace session and reloads the draft.</summary>
    /// <param name="session">The session to edit through.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public void AttachSession(IEditorWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (ReferenceEquals(_session, session))
        {
            Reload();
            return;
        }

        DetachSession();
        _session = session;
        _session.StateChanged += OnSessionStateChanged;
        Reload();
    }

    /// <summary>Detaches the current session, if any.</summary>
    public void DetachSession()
    {
        if (_session is not null)
        {
            _session.StateChanged -= OnSessionStateChanged;
            _session = null;
        }

        _draft = null;
        _tilesets.Clear();
        _assets.Clear();
        _usages.Clear();
        _atlasTiles.Clear();
        _pendingTiles = [];
        _selectedTileset = null;
        _selectedAsset = null;
        _usageIndex = AssetUsageIndex.Build(ContentSnapshot.Empty);
        _diagnostics = [];
        PageSize = ImageSize.Empty;
        SetPageBitmap(null);
        PreviewStatus = "Select an asset or a tileset to preview its page.";
        OnPropertyChanged(nameof(SelectedTileset));
        OnPropertyChanged(nameof(SelectedAsset));
        RaiseCommandStates();
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Selects an asset for the usage view and makes its page the atlas page.</summary>
    /// <param name="asset">The asset identity.</param>
    public void SelectAsset(AssetId asset) =>
        SelectedAsset = _assets.FirstOrDefault(choice => choice.Id == asset);

    /// <summary>Selects the tileset a document path addresses.</summary>
    /// <param name="path">The document path to reveal.</param>
    /// <returns><see langword="true"/> when the path addresses a draft tileset.</returns>
    /// <remarks>
    /// The shell calls this from navigate-to-source so a tileset diagnostic opens the exact tileset.
    /// </remarks>
    public bool Select(DocumentPath path)
    {
        if (path.Kind != DocumentKind.Definition || path.DefinitionKind != DefinitionKind.Tileset)
        {
            return false;
        }

        var entry = _tilesets.FirstOrDefault(candidate => candidate.Id == path.Id);
        if (entry is null)
        {
            return false;
        }

        SelectedTileset = entry;
        return true;
    }

    /// <summary>Generates a row-major tile grid from the selected page.</summary>
    public void GenerateGrid()
    {
        if (_pageSize.Width <= 0 || _pageSize.Height <= 0)
        {
            Status = "Select an asset page or a tileset with a known texture page before generating a grid.";
            return;
        }

        if (TileWidth <= 0 || TileHeight <= 0)
        {
            Status = "The tile width and height must be positive.";
            return;
        }

        _pendingTiles = TileGridBuilder.Build(_pageSize, TileWidth, TileHeight);
        Status = FormattableString.Invariant(
            $"Generated {_pendingTiles.Length} tile(s) of {TileWidth}×{TileHeight} from the {_pageSize.Width}×{_pageSize.Height} page.");
        ReloadAtlasRows();
        RefreshDiagnostics();
    }

    /// <summary>Stages the pending tile grid on the selected tileset.</summary>
    public void ApplyGrid()
    {
        if (_session is null || SelectedTileset is not { } selection || _pendingTiles.Length == 0)
        {
            Status = "Select a tileset and generate a grid before applying it.";
            return;
        }

        if (_draft is null)
        {
            return;
        }

        var id = new ContentId<TilesetDefinition>(selection.Id);
        if (!_draft.Definitions.Tilesets.TryGet(id, out var tileset))
        {
            Status = "The selected tileset is no longer in the draft.";
            return;
        }

        var updated = tileset with
        {
            TileWidth = TileWidth,
            TileHeight = TileHeight,
            Tiles = _pendingTiles,
        };

        var blocking = TilesetAtlasValidator
            .Validate(updated, _pageSize)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        if (blocking.Length > 0)
        {
            Status = FormattableString.Invariant(
                $"The tile grid was not staged: {blocking[0].Message}");
            return;
        }

        try
        {
            _session.Apply(new UpdateDefinitionEdit<TilesetDefinition>(id, updated));
            Status = FormattableString.Invariant($"Staged tile grid for tileset {selection.Id:D}.");
            EditStaged?.Invoke(this, EventArgs.Empty);
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
        }
    }

    /// <summary>Evaluates whether the selected asset may be removed.</summary>
    public void RemoveSelectedAsset()
    {
        if (SelectedAsset is not { } asset)
        {
            Status = "Select an asset first.";
            return;
        }

        var decision = AssetRemovalPolicy.Evaluate(asset.Id, _usageIndex);
        Status = decision.Message;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachSession();
        SetPageBitmap(null);
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload();

    private void Reload()
    {
        _draft = _session is not null && _session.TryGetDraftSnapshot(out var snapshot)
            ? snapshot
            : null;

        var previousTileset = _selectedTileset?.Id;
        var previousAsset = _selectedAsset?.Id;
        _tilesets.Clear();
        if (_draft is not null)
        {
            foreach (var tileset in _draft.Definitions.Tilesets.Items)
            {
                _tilesets.Add(new TilesetListEntry(
                    tileset.Id.Value,
                    DefinitionLabel.For(tileset.Id.Value, tileset.Name, _draft.Localization)));
            }
        }

        _selectedTileset = previousTileset is { } id
            ? _tilesets.FirstOrDefault(entry => entry.Id == id)
            : _tilesets.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedTileset));
        RaiseCommandStates();

        _usageIndex = _draft is null
            ? AssetUsageIndex.Build(ContentSnapshot.Empty)
            : AssetUsageIndex.Build(_draft);
        RefreshAssets();

        var chosen = _newImage?.Id;
        Images = [.. _assets.Where(choice => _draft!.Assets.TryGet(choice.Id, out var asset) &&
            asset.Kind == AssetKind.Texture && choice.Id != BlankTileAsset.Id)];
        _newImage = Images.FirstOrDefault(choice => choice.Id == chosen);
        OnPropertyChanged(nameof(Images));
        OnPropertyChanged(nameof(NewImage));

        _selectedAsset = previousAsset is { } assetId
            ? _assets.FirstOrDefault(choice => choice.Id == assetId)
            : null;
        OnPropertyChanged(nameof(SelectedAsset));
        RefreshUsages();
        ReloadAtlas();
    }

    private void ReloadAtlas()
    {
        _pendingTiles = [];
        if (!TryGetSelectedTileset(out var tileset))
        {
            _atlasTiles.Clear();
            RefreshPage();
            RefreshDiagnostics();
            return;
        }

        TileWidth = tileset.TileWidth > 0 ? tileset.TileWidth : TileWidth;
        TileHeight = tileset.TileHeight > 0 ? tileset.TileHeight : TileHeight;
        _pendingTiles = tileset.Tiles;
        ReloadAtlasRows();
        RefreshPage();
        RefreshDiagnostics();
    }

    /// <summary>Points the atlas page at the selected asset, or at the selected tileset's texture.</summary>
    private void RefreshPage()
    {
        var size = ImageSize.Empty;
        var asset = default(AssetId);
        if (SelectedAsset is { } choice)
        {
            (size, asset) = (choice.Size, choice.Id);
        }
        else if (TryGetSelectedTileset(out var tileset) &&
                 _draft is not null &&
                 _draft.Assets.TryGet(tileset.Texture, out var descriptor))
        {
            (size, asset) = (new ImageSize(descriptor.Width, descriptor.Height), descriptor.Id);
        }

        PageSize = size;
        var file = asset.IsEmpty ? null : _images.FileOf(asset);
        if (size.Width <= 0 || size.Height <= 0)
        {
            SetPageBitmap(null);
            PreviewStatus = "Select an image or a tileset to preview it.";
        }
        else if (file is not null && File.Exists(file))
        {
            SetPageBitmap(new Bitmap(file));
            PreviewStatus = FormattableString.Invariant($"Preview {size.Width}×{size.Height}.");
        }
        else
        {
            SetPageBitmap(null);
            PreviewStatus = "The image file is missing.";
        }

        RaiseCommandStates();
    }

    private bool TryGetSelectedTileset([NotNullWhen(true)] out TilesetDefinition? tileset)
    {
        tileset = null;
        return _draft is not null &&
            SelectedTileset is { } selection &&
            _draft.Definitions.Tilesets.TryGet(
                new ContentId<TilesetDefinition>(selection.Id),
                out tileset);
    }

    private void ReloadAtlasRows()
    {
        _atlasTiles.Clear();
        foreach (var tile in _pendingTiles.Sort(static (left, right) => left.Index.CompareTo(right.Index)))
        {
            _atlasTiles.Add(new AtlasTileRow(tile.Index, tile.SourceX, tile.SourceY, tile.Width, tile.Height));
        }

        OnPropertyChanged(nameof(AtlasTiles));
    }

    private void RefreshAssets()
    {
        var previous = _selectedAsset?.Id;
        _assets.Clear();
        var seen = new HashSet<AssetId>();
        if (_draft is not null)
        {
            foreach (var asset in _draft.Assets.Items)
            {
                if (asset.Id.IsEmpty || !seen.Add(asset.Id))
                {
                    continue;
                }

                _assets.Add(new AssetChoice(
                    asset.Id,
                    asset.ContentHash,
                    new ImageSize(asset.Width, asset.Height),
                    Path.GetFileName(_images.FileOf(asset.Id)) ?? FormattableString.Invariant($"{asset.Kind} · {asset.Id.Value:D}")));
            }
        }

        _selectedAsset = previous is { } id
            ? _assets.FirstOrDefault(choice => choice.Id == id)
            : null;
        OnPropertyChanged(nameof(Assets));
        OnPropertyChanged(nameof(SelectedAsset));
    }

    private void RefreshUsages()
    {
        _usages.Clear();
        _usageKinds.Clear();
        if (SelectedAsset is { } asset)
        {
            foreach (var usage in _usageIndex.UsageFor(asset.Id))
            {
                _usages.Add(usage);
                if (!_usageKinds.Contains(usage.Kind))
                {
                    _usageKinds.Add(usage.Kind);
                }
            }
        }

        OnPropertyChanged(nameof(Usages));
        OnPropertyChanged(nameof(UsageKinds));
    }

    private void RefreshDiagnostics()
    {
        var builder = ImmutableArray.CreateBuilder<Diagnostic>();
        if (_draft is not null && SelectedTileset is { } selection)
        {
            var id = new ContentId<TilesetDefinition>(selection.Id);
            if (_draft.Definitions.Tilesets.TryGet(id, out var tileset))
            {
                var candidate = tileset with
                {
                    TileWidth = TileWidth,
                    TileHeight = TileHeight,
                    Tiles = _pendingTiles,
                };
                builder.AddRange(TilesetAtlasValidator.Validate(candidate, _pageSize));
            }
        }

        _diagnostics = builder.ToImmutable();
        OnPropertyChanged(nameof(EditorDiagnostics));
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseCommandStates()
    {
        NewTilesetCommand.RaiseCanExecuteChanged();
        DeleteTilesetCommand.RaiseCanExecuteChanged();
        GenerateGridCommand.RaiseCanExecuteChanged();
        ApplyGridCommand.RaiseCanExecuteChanged();
        RemoveAssetCommand.RaiseCanExecuteChanged();
    }

    private void SetPageBitmap(Bitmap? bitmap)
    {
        _pageBitmap?.Dispose();
        PageBitmap = bitmap;
        if (bitmap is null)
        {
        }
    }
}

/// <summary>One asset offered by the usage view.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Hash">The asset content hash.</param>
/// <param name="Size">The asset page size, or <see cref="ImageSize.Empty"/> for a non-visual asset.</param>
/// <param name="Label">The display label.</param>
public sealed record AssetChoice(AssetId Id, ContentHash Hash, ImageSize Size, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}
