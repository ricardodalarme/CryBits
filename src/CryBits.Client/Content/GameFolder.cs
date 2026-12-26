using CryBits.Content.Assets;
using CryBits.Content.Bundles;
using CryBits.Content.Catalogs;
using CryBits.Content.Reading;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Rendering.Assets;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Client.Content;

/// <summary>
/// A compiled game on disk: the content bundle the server also runs, its images, and the optional
/// <c>ui</c> folder with the Gum project.
/// </summary>
public sealed class GameFolder : IContentSnapshotLoader, IAssetImageSource
{
    private readonly byte[] _bundle;
    private readonly ContentCache _cache;
    private readonly ContentSnapshot _snapshot;
    private readonly Dictionary<AssetId, CompiledAsset> _assets;
    private readonly Dictionary<int, AtlasPage> _pages;
    private readonly ImmutableArray<ContentUiFile> _uiFiles;

    private GameFolder(
        string root,
        byte[] bundle,
        ContentCache cache,
        ContentSnapshot snapshot,
        AssetSection assets,
        ImmutableArray<ContentUiFile> uiFiles)
    {
        Root = root;
        _bundle = bundle;
        _cache = cache;
        _snapshot = snapshot;
        _assets = assets.Assets.ToDictionary(static asset => asset.Id);
        _pages = assets.Pages.ToDictionary(static page => page.Index);
        _uiFiles = uiFiles;
    }

    /// <summary>The folder the bundle was read from.</summary>
    public string Root { get; }

    /// <summary>The decoded content.</summary>
    public ContentSnapshot Snapshot => _snapshot;

    /// <summary>The Gum interface files compiled into the client part of the bundle, in path order.</summary>
    public ImmutableArray<ContentUiFile> UiFiles => _uiFiles;

    /// <summary>Reads a compiled game.</summary>
    /// <param name="path">The folder holding one <c>.cbz</c> bundle, or the bundle file itself.</param>
    /// <param name="cache">The cache the session activates the revision from.</param>
    /// <param name="modules">
    /// The game's modules, so the content also holds the definitions they add; <see langword="null"/> for none.
    /// </param>
    /// <returns>The loaded game.</returns>
    /// <exception cref="InvalidDataException">There is no readable bundle at the path.</exception>
    public static GameFolder Open(string path, ContentCache cache, GameModel? modules = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(cache);

        string file = FindBundle(Path.GetFullPath(path));
        byte[] bundle = File.ReadAllBytes(file);
        ContentHash schema = ContentSchemaIdentity.Compute(ContentSchemaVersion.Current);

        ContentSnapshotReadResult decoded = ContentBundleSnapshotReader.Read(
            bundle,
            schema,
            effects: ModuleFolder.LoadEffects(Path.GetDirectoryName(file)!, new RpgShared()));
        if (decoded.Snapshot is null)
        {
            throw new InvalidDataException($"{file}: {decoded.Error?.Message}");
        }

        ContentBundleReadResult container = ContentBundleReader.Read(bundle, schema);
        ContentSection section = container.Bundle!.Sections.Single(
            static s => (ushort)s.Id == (ushort)ContentSectionId.Assets);
        ImmutableArray<ContentUiFile> uiFiles = [];
        ContentSection? uiSection = container.Bundle.Sections.FirstOrDefault(
            static s => (ushort)s.Id == (ushort)ContentSectionId.UiFiles);
        if (uiSection is { Payload.Length: > 0 } present)
        {
            try
            {
                uiFiles = UiFilesSectionReader.Read(present.Payload.Span);
            }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException($"{file}: {exception.Message}", exception);
            }
        }

        var snapshot = decoded.Snapshot;
        if (modules is not null)
        {
            snapshot = snapshot.WithDefinitions(
                modules.LoadDefinitions(Path.GetDirectoryName(file)!, snapshot.Definitions));
        }

        return new GameFolder(
            Path.GetDirectoryName(file)!,
            bundle,
            cache,
            snapshot,
            AssetSectionCodec.Read(section.Payload.Span),
            uiFiles);
    }

    /// <inheritdoc />
    public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
    {
        if (!revision.IsEmpty && revision != _snapshot.Revision)
        {
            return Task.FromResult(ContentSnapshotLoadResult.Fail(
                revision,
                $"The server runs content {revision.Value:D} and this game folder is {_snapshot.Revision.Value:D}. " +
                "Build the game once and give both programs the same folder."));
        }

        ContentHash hash = ContentHash.From(_bundle);
        _cache.Store(_snapshot.Revision, hash, _bundle);
        return Task.FromResult(ContentSnapshotLoadResult.Ok(_snapshot, hash));
    }

    /// <inheritdoc />
    public bool TryGet(AssetId id, [NotNullWhen(true)] out AssetImage? image)
    {
        image = null;
        if (!_assets.TryGetValue(id, out CompiledAsset? asset)
            || asset.Rect is not { } rect
            || rect.Width <= 0
            || rect.Height <= 0
            || !_pages.TryGetValue(asset.Descriptor.AtlasPage, out AtlasPage? page))
        {
            return false;
        }

        var format = page.Format == AtlasPageFormat.Alpha8 ? AssetImageFormat.Alpha8 : AssetImageFormat.Rgba8888;
        int bytes = AssetImage.BytesPerPixel(format);
        var pixels = new byte[rect.Width * rect.Height * bytes];
        ReadOnlySpan<byte> source = page.Pixels.AsSpan();
        for (var row = 0; row < rect.Height; row++)
        {
            source.Slice((((rect.Y + row) * page.Width) + rect.X) * bytes, rect.Width * bytes)
                .CopyTo(pixels.AsSpan(row * rect.Width * bytes));
        }

        image = new AssetImage(rect.Width, rect.Height, format, pixels);
        return true;
    }

    /// <summary>The bytes of a sound or music asset of the game.</summary>
    /// <param name="id">The asset.</param>
    /// <param name="bytes">A WAV or OGG file.</param>
    /// <returns>Whether the game has that audio.</returns>
    public bool TryGetAudio(AssetId id, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = _assets.TryGetValue(id, out CompiledAsset? asset) && asset.Audio is not null && !asset.Blob.IsDefaultOrEmpty
            ? [.. asset.Blob]
            : null;
        return bytes is not null;
    }

    private static string FindBundle(string path)
    {
        if (File.Exists(path))
        {
            return path;
        }

        string[] bundles = Directory.Exists(path) ? Directory.GetFiles(path, "*.cbz") : [];
        return bundles.Length == 1
            ? bundles[0]
            : throw new InvalidDataException(
                $"{path}: expected one compiled bundle (*.cbz), found {bundles.Length}. Build the game first.");
    }
}
