using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Assets;
using CryBits.Content.Bundles;
using CryBits.Content.Catalogs;
using CryBits.Content.Reading;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Rendering.Assets;

namespace CryBits.Client.Content;

/// <summary>
/// A compiled game on disk: the content bundle the server also runs, its images, and the optional
/// <c>ui</c> folder with the Gum project.
/// </summary>
public sealed class GameFolder : IContentSnapshotLoader, IAssetImageSource
{
    private readonly string _file;
    private readonly GameModel? _modules;
    private readonly ContentCache _cache;
    private Compiled _compiled;

    private GameFolder(string file, GameModel? modules, ContentCache cache)
    {
        _file = file;
        _modules = modules;
        _cache = cache;
        Root = Path.GetDirectoryName(file)!;
        _compiled = Read(file, modules);
    }

    /// <summary>The folder the bundle was read from.</summary>
    public string Root { get; }

    /// <summary>The decoded content.</summary>
    public ContentSnapshot Snapshot => _compiled.Snapshot;

    /// <summary>The Gum interface files compiled into the client part of the bundle, in path order.</summary>
    public ImmutableArray<ContentUiFile> UiFiles => _compiled.UiFiles;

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

        return new GameFolder(FindBundle(Path.GetFullPath(path)), modules, cache);
    }

    private static Compiled Read(string file, GameModel? modules)
    {
        var bundle = File.ReadAllBytes(file);
        var schema = ContentSchemaIdentity.Compute(ContentSchemaVersion.Current);

        var decoded = ContentBundleSnapshotReader.Read(
            bundle,
            schema,
            effects: ModuleFolder.LoadContent(Path.GetDirectoryName(file)!, new RpgShared()).Effects
        );
        if (decoded.Snapshot is null)
        {
            throw new InvalidDataException($"{file}: {decoded.Error?.Message}");
        }

        var container = ContentBundleReader.Read(bundle, schema);
        var section = container.Bundle!.Sections.Single(static s => (ushort)s.Id == (ushort)ContentSectionId.Assets);
        ImmutableArray<ContentUiFile> uiFiles = [];
        ContentSection? uiSection = container.Bundle.Sections.FirstOrDefault(static s =>
            (ushort)s.Id == (ushort)ContentSectionId.UiFiles
        );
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
                modules.LoadDefinitions(Path.GetDirectoryName(file)!, snapshot.Definitions)
            );
        }

        var assetSection = AssetSectionCodec.Read(section.Payload.Span);
        return new Compiled(
            bundle,
            snapshot,
            assetSection.Assets.ToDictionary(static asset => asset.Id),
            assetSection.Pages.ToDictionary(static page => page.Index),
            uiFiles
        );
    }

    /// <inheritdoc />
    /// <remarks>
    /// A server that reloaded its content names a new revision, so the bundle is read again from disk. Images and
    /// interface files already on screen change the next time the game starts.
    /// </remarks>
    public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
    {
        if (!revision.IsEmpty && revision != _compiled.Snapshot.Revision)
        {
            try
            {
                var fresh = Read(_file, _modules);
                if (fresh.Snapshot.Revision == revision)
                {
                    _compiled = fresh;
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException)
            {
                return Task.FromResult(ContentSnapshotLoadResult.Fail(revision, exception.Message));
            }
        }

        var current = _compiled;
        if (!revision.IsEmpty && revision != current.Snapshot.Revision)
        {
            return Task.FromResult(
                ContentSnapshotLoadResult.Fail(
                    revision,
                    $"The server runs content {revision.Value:D} and this game folder is {current.Snapshot.Revision.Value:D}. "
                        + "Build the game once and give both programs the same folder."
                )
            );
        }

        var hash = ContentHash.From(current.Bundle);
        _cache.Store(current.Snapshot.Revision, hash, current.Bundle);
        return Task.FromResult(ContentSnapshotLoadResult.Ok(current.Snapshot, hash));
    }

    /// <inheritdoc />
    public bool TryGet(AssetId id, [NotNullWhen(true)] out AssetImage? image)
    {
        image = null;
        if (
            !_compiled.Assets.TryGetValue(id, out var asset)
            || asset.Rect is not { } rect
            || rect.Width <= 0
            || rect.Height <= 0
            || !_compiled.Pages.TryGetValue(asset.Descriptor.AtlasPage, out var page)
        )
        {
            return false;
        }

        var format = page.Format == AtlasPageFormat.Alpha8 ? AssetImageFormat.Alpha8 : AssetImageFormat.Rgba8888;
        var bytes = AssetImage.BytesPerPixel(format);
        var pixels = new byte[rect.Width * rect.Height * bytes];
        var source = page.Pixels.AsSpan();
        for (var row = 0; row < rect.Height; row++)
        {
            source
                .Slice((((rect.Y + row) * page.Width) + rect.X) * bytes, rect.Width * bytes)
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
        bytes =
            _compiled.Assets.TryGetValue(id, out var asset) && asset.Audio is not null && !asset.Blob.IsDefaultOrEmpty
                ? [.. asset.Blob]
                : null;
        return bytes is not null;
    }

    private sealed record Compiled(
        byte[] Bundle,
        ContentSnapshot Snapshot,
        Dictionary<AssetId, CompiledAsset> Assets,
        Dictionary<int, AtlasPage> Pages,
        ImmutableArray<ContentUiFile> UiFiles
    );

    private static string FindBundle(string path)
    {
        if (File.Exists(path))
        {
            return path;
        }

        var bundles = Directory.Exists(path) ? Directory.GetFiles(path, "*.cbz") : [];
        return bundles.Length == 1
            ? bundles[0]
            : throw new InvalidDataException(
                $"{path}: expected one compiled bundle (*.cbz), found {bundles.Length}. Build the game first."
            );
    }
}
