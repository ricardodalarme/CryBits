using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Rendering;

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
    public override string ToString() => FormattableString.Invariant($"#{Index} · {X},{Y} · {Width}×{Height}");
}

/// <summary>
/// The Tilesets module: new tilesets, atlas preview, tile-grid authoring, and asset usage.
/// </summary>
/// <remarks>
/// <para>
/// Tiles have the game's tile size, because a map draws them at that size.
/// </para>
/// <para>
/// A tileset is a definition, so creating, cutting and removing one can be undone. Files are imported and
/// removed in the assets module.
/// </para>
/// </remarks>
public sealed class TilesetEditorViewModel : EditorModuleViewModel, IDisposable
{
    private readonly EditorAssetImageSource _images;
    private readonly ObservableCollection<TilesetListEntry> _tilesets = [];
    private readonly ObservableCollection<AtlasTileRow> _atlasTiles = [];
    private readonly ObservableCollection<string> _autotiles = [];
    private readonly ObservableCollection<AssetUsage> _usages = [];
    private readonly ObservableCollection<string> _usageKinds = [];
    private readonly ObservableCollection<AssetChoice> _assets = [];

    private IProjectSession? _session;
    private ContentSnapshot? _draft;
    private AssetUsageIndex _usageIndex = AssetUsageIndex.Build(ContentSnapshot.Empty);
    private TilesetListEntry? _selectedTileset;
    private AssetChoice? _selectedAsset;
    private ImmutableArray<TilesetTile> _pendingTiles = [];
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private bool _disposed;
    private AssetChoice? _newImage;

    /// <summary>Creates the module.</summary>
    public TilesetEditorViewModel(EditorAssetImageSource images)
        : base("tilesets", "Tilesets", "Cut images into tiles and see where each asset is used.")
    {
        _images = images;

        GenerateGridCommand = new RelayCommand(GenerateGrid, () => PageSize.Width > 0 && PageSize.Height > 0);
        ApplyGridCommand = new RelayCommand(ApplyGrid, () =>
            _session is not null && SelectedTileset is not null && _pendingTiles.Length > 0
        );
        NewTilesetCommand = new RelayCommand(() => CreateTileset(), () => _session is not null);
        DeleteTilesetCommand = new AsyncRelayCommand(
            RequestDeleteAsync,
            () => _session is not null && SelectedTileset is not null,
            exception => Status = exception.Message
        );
    }

    /// <summary>The tilesets in the draft.</summary>
    public IReadOnlyList<TilesetListEntry> Tilesets => _tilesets;

    /// <summary>The draft assets plus imported candidates, for the usage view.</summary>
    public IReadOnlyList<AssetChoice> Assets => _assets;

    /// <summary>The atlas tile rows of the selected tileset or pending grid.</summary>
    public IReadOnlyList<AtlasTileRow> AtlasTiles => _atlasTiles;

    /// <summary>The autotile rules of the selected tileset, as readable rows.</summary>
    public IReadOnlyList<string> Autotiles => _autotiles;

    /// <summary>The references to the selected asset.</summary>
    public IReadOnlyList<AssetUsage> Usages => _usages;

    /// <summary>The reference kinds found for the selected asset.</summary>
    public IReadOnlyList<string> UsageKinds => _usageKinds;

    /// <summary>The atlas diagnostics of the selected tileset.</summary>
    public override IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <inheritdoc />
    public override bool Handles(DocumentPath path) =>
        path.Kind == DocumentKind.Definition && path.Type == ContentType.Of<TilesetDefinition>();

    /// <inheritdoc />
    public override void Reveal(DocumentPath path) => Select(path);

    /// <inheritdoc />
    public override string? NameOf(DocumentPath path) =>
        _draft is null || path.Type is not { } type ? null : DefinitionNames.Find(_draft, type, path.Id);

    /// <summary>The tile width used by the grid builder.</summary>
    public int TileWidth
    {
        get;
        set => SetProperty(ref field, value);
    } = 32;

    /// <summary>The tile height used by the grid builder.</summary>
    public int TileHeight
    {
        get;
        set => SetProperty(ref field, value);
    } = 32;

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
        get;
        private set => SetProperty(ref field, value);
    } = ImageSize.Empty;

    /// <summary>The preview bitmap, or <see langword="null"/> when the payload is not held locally.</summary>
    public Bitmap? PageBitmap
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Explains the atlas preview state, including why a page cannot be shown.</summary>
    public string PreviewStatus
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Select an asset or a tileset to preview its page.";

    /// <summary>The command that derives a tile grid from the page size.</summary>
    public RelayCommand GenerateGridCommand { get; }

    /// <summary>The command that stages the pending tile grid on the selected tileset.</summary>
    public RelayCommand ApplyGridCommand { get; }

    /// <summary>The command that makes a tileset from <see cref="NewImage"/>.</summary>
    public RelayCommand NewTilesetCommand { get; }

    /// <summary>The command that removes the selected tileset.</summary>
    public AsyncRelayCommand DeleteTilesetCommand { get; }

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
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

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
        RaiseEditStaged();
        return true;
    }

    private async Task RequestDeleteAsync()
    {
        if (_draft is null || SelectedTileset is not { } selection)
        {
            return;
        }

        var usedBy = DefinitionNames.UsesOf(_draft, ContentType.Of<TilesetDefinition>(), selection.Id);
        if (await ConfirmDeleteAsync(selection.Label, "tileset", usedBy).ConfigureAwait(true))
        {
            DeleteTileset();
        }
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
        RaiseEditStaged();
    }

    /// <summary>Attaches a workspace session and reloads the draft.</summary>
    /// <param name="session">The session to edit through.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public override void AttachSession(IProjectSession session)
    {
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
        _session?.StateChanged -= OnSessionStateChanged;
        _session = null;

        _draft = null;
        _tilesets.Clear();
        _assets.Clear();
        _usages.Clear();
        _atlasTiles.Clear();
        _autotiles.Clear();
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
        RaiseDiagnosticsChanged();
    }

    /// <summary>Selects an asset for the usage view and makes its page the atlas page.</summary>
    /// <param name="asset">The asset identity.</param>
    public void SelectAsset(AssetId asset) => SelectedAsset = _assets.FirstOrDefault(choice => choice.Id == asset);

    /// <summary>Selects the tileset a document path addresses.</summary>
    /// <param name="path">The document path to reveal.</param>
    /// <returns><see langword="true"/> when the path addresses a draft tileset.</returns>
    /// <remarks>
    /// The shell calls this from navigate-to-source so a tileset diagnostic opens the exact tileset.
    /// </remarks>
    public bool Select(DocumentPath path)
    {
        if (path.Kind != DocumentKind.Definition || path.Type != ContentType.Of<TilesetDefinition>())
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
        if (PageSize.Width <= 0 || PageSize.Height <= 0)
        {
            Status = "Select an asset page or a tileset with a known texture page before generating a grid.";
            return;
        }

        if (TileWidth <= 0 || TileHeight <= 0)
        {
            Status = "The tile width and height must be positive.";
            return;
        }

        _pendingTiles = TileGridBuilder.Build(PageSize, TileWidth, TileHeight);
        Status = FormattableString.Invariant(
            $"Generated {_pendingTiles.Length} tile(s) of {TileWidth}×{TileHeight} from the {PageSize.Width}×{PageSize.Height} page."
        );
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

        var updated = tileset with { TileWidth = TileWidth, TileHeight = TileHeight, Tiles = _pendingTiles };

        var blocking = TilesetAtlasValidator
            .Validate(updated, PageSize)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        if (blocking.Length > 0)
        {
            Status = FormattableString.Invariant($"The tile grid was not staged: {blocking[0].Message}");
            return;
        }

        try
        {
            _session.Apply(new UpdateDefinitionEdit<TilesetDefinition>(id, updated));
            Status = FormattableString.Invariant($"Staged tile grid for tileset {selection.Id:D}.");
            RaiseEditStaged();
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
        }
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
        _draft = _session is not null && _session.TryGetDraftSnapshot(out var snapshot) ? snapshot : null;

        var previousTileset = _selectedTileset?.Id;
        var previousAsset = _selectedAsset?.Id;
        _tilesets.Clear();
        if (_draft is not null)
        {
            foreach (var tileset in _draft.Definitions.Tilesets.Items)
            {
                _tilesets.Add(
                    new TilesetListEntry(
                        tileset.Id.Value,
                        DefinitionLabel.For(tileset.Id.Value, tileset.Name, _draft.Localization)
                    )
                );
            }
        }

        _selectedTileset = previousTileset is { } id
            ? _tilesets.FirstOrDefault(entry => entry.Id == id)
            : _tilesets.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedTileset));
        RaiseCommandStates();

        _usageIndex = _draft is null ? AssetUsageIndex.Build(ContentSnapshot.Empty) : AssetUsageIndex.Build(_draft);
        RefreshAssets();

        var chosen = _newImage?.Id;
        Images =
        [
            .. _assets.Where(choice =>
                _draft!.Assets.TryGet(choice.Id, out var asset)
                && asset.Kind == AssetKind.Texture
                && choice.Id != BlankTileAsset.Id
            ),
        ];
        _newImage = Images.FirstOrDefault(choice => choice.Id == chosen);
        OnPropertyChanged(nameof(Images));
        OnPropertyChanged(nameof(NewImage));

        _selectedAsset = previousAsset is { } assetId ? _assets.FirstOrDefault(choice => choice.Id == assetId) : null;
        OnPropertyChanged(nameof(SelectedAsset));
        RefreshUsages();
        ReloadAtlas();
    }

    private void ReloadAtlas()
    {
        _pendingTiles = [];
        _autotiles.Clear();
        if (!TryGetSelectedTileset(out var tileset))
        {
            _atlasTiles.Clear();
            OnPropertyChanged(nameof(Autotiles));
            RefreshPage();
            RefreshDiagnostics();
            return;
        }

        TileWidth = tileset.TileWidth > 0 ? tileset.TileWidth : TileWidth;
        TileHeight = tileset.TileHeight > 0 ? tileset.TileHeight : TileHeight;
        _pendingTiles = tileset.Tiles;
        foreach (var autotile in tileset.Autotiles)
        {
            _autotiles.Add(
                FormattableString.Invariant($"{autotile.Name} · {autotile.Layout} · {autotile.Tiles.Length} tiles")
            );
        }

        OnPropertyChanged(nameof(Autotiles));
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
        else if (
            TryGetSelectedTileset(out var tileset)
            && _draft is not null
            && _draft.Assets.TryGet(tileset.Texture, out var descriptor)
        )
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
        return _draft is not null
            && SelectedTileset is { } selection
            && _draft.Definitions.Tilesets.TryGet(new ContentId<TilesetDefinition>(selection.Id), out tileset);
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

                _assets.Add(
                    new AssetChoice(
                        asset.Id,
                        asset.ContentHash,
                        new ImageSize(asset.Width, asset.Height),
                        Path.GetFileName(_images.FileOf(asset.Id))
                            ?? FormattableString.Invariant($"{asset.Kind} · {asset.Id.Value:D}")
                    )
                );
            }
        }

        _selectedAsset = previous is { } id ? _assets.FirstOrDefault(choice => choice.Id == id) : null;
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
                var candidate = tileset with { TileWidth = TileWidth, TileHeight = TileHeight, Tiles = _pendingTiles };
                builder.AddRange(TilesetAtlasValidator.Validate(candidate, PageSize));
            }
        }

        _diagnostics = builder.ToImmutable();
        OnPropertyChanged(nameof(EditorDiagnostics));
        RaiseDiagnosticsChanged();
    }

    private void RaiseCommandStates()
    {
        NewTilesetCommand.RaiseCanExecuteChanged();
        DeleteTilesetCommand.RaiseCanExecuteChanged();
        GenerateGridCommand.RaiseCanExecuteChanged();
        ApplyGridCommand.RaiseCanExecuteChanged();
    }

    private void SetPageBitmap(Bitmap? bitmap)
    {
        PageBitmap?.Dispose();
        PageBitmap = bitmap;
        if (bitmap is null) { }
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
