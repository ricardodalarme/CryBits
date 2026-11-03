using CryBits.Client.Runtime.Content;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Client;
using CryBits.Content.Format.Reading;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Client.Composition.Content;

/// <summary>
/// Loads one complete content snapshot for a revision.
/// </summary>
/// <remarks>
/// The loader is the host's content entry point. A service-backed loader downloads the bundle for the
/// announced revision, verifies its hash, decodes it against the configured schema identity, and only then
/// stages it for activation. A local loader reads the same bundle from disk. Neither one switches the
/// active revision by itself: the caller activates the returned snapshot between frames.
/// </remarks>
public interface IContentSnapshotLoader
{
    /// <summary>Loads the snapshot of one revision.</summary>
    /// <param name="revision">The revision to load; empty asks for the live revision.</param>
    /// <param name="ct">Cancels the transfer.</param>
    /// <returns>The decoded snapshot or a structured failure.</returns>
    Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default);
}

/// <summary>
/// The outcome of loading one content snapshot.
/// </summary>
/// <param name="Success">Whether a snapshot is available.</param>
/// <param name="Snapshot">The decoded snapshot, or <see langword="null"/>.</param>
/// <param name="Revision">The revision that was loaded.</param>
/// <param name="BundleHash">The verified SHA-256 identity of the bundle.</param>
/// <param name="Error">A player-safe failure detail, or <see langword="null"/>.</param>
public readonly record struct ContentSnapshotLoadResult(
    bool Success,
    CryBits.Content.Catalogs.ContentSnapshot? Snapshot,
    ContentRevision Revision,
    ContentHash BundleHash,
    string? Error)
{
    /// <summary>Creates a successful load.</summary>
    /// <param name="snapshot">The decoded snapshot.</param>
    /// <param name="bundleHash">The verified bundle identity.</param>
    /// <returns>The result.</returns>
    public static ContentSnapshotLoadResult Ok(
        CryBits.Content.Catalogs.ContentSnapshot snapshot,
        ContentHash bundleHash) =>
        new(true, snapshot, snapshot.Revision, bundleHash, null);

    /// <summary>Creates a failed load.</summary>
    /// <param name="revision">The revision that failed.</param>
    /// <param name="error">The detail.</param>
    /// <returns>The result.</returns>
    public static ContentSnapshotLoadResult Fail(ContentRevision revision, string error) =>
        new(false, null, revision, ContentHash.Empty, error);
}

/// <summary>
/// Downloads content bundles from the content service and decodes them.
/// </summary>
/// <remarks>
/// The host owns this object for the life of the client. It is not created when the client is offline, so
/// a container without a content service never holds a gRPC channel.
/// </remarks>
public sealed class ContentServiceSnapshotLoader : IContentSnapshotLoader, IDisposable
{
    private readonly ContentServiceClient _client;
    private readonly ContentCache _cache;
    private readonly ContentFileStore _store;
    private readonly ContentHash _schemaHash;

    /// <summary>Creates the loader.</summary>
    /// <param name="client">The content service client.</param>
    /// <param name="cache">The in-memory cache that receives the bundle.</param>
    /// <param name="store">The file-backed store that mirrors it.</param>
    /// <param name="schemaHash">The schema identity the runtime accepts.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaHash"/> is empty.</exception>
    public ContentServiceSnapshotLoader(
        ContentServiceClient client,
        ContentCache cache,
        ContentFileStore store,
        ContentHash schemaHash)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _store = store ?? throw new ArgumentNullException(nameof(store));

        if (schemaHash == ContentHash.Empty)
        {
            throw new ArgumentException("A content loader needs a schema identity.", nameof(schemaHash));
        }

        _schemaHash = schemaHash;
    }

    /// <inheritdoc />
    public async Task<ContentSnapshotLoadResult> LoadAsync(
        ContentRevision revision,
        CancellationToken ct = default)
    {
        if (revision.IsEmpty)
        {
            return ContentSnapshotLoadResult.Fail(revision, "A content service download needs a real revision.");
        }

        byte[] bundle;
        ContentHash bundleHash;

        // The file store is the persistent cache: a bundle downloaded by an earlier process is a verified
        // hit and must not be fetched again.
        if (_store.TryReadRevision(revision, out ContentHash storedHash, out ReadOnlyMemory<byte> stored)
            && stored.Length > 0)
        {
            bundle = stored.ToArray();
            bundleHash = storedHash;
        }
        else
        {
            try
            {
                using var stream = new MemoryStream();
                await _client.DownloadBundleAsync(revision, stream, ct).ConfigureAwait(false);
                bundle = stream.ToArray();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return ContentSnapshotLoadResult.Fail(revision, exception.Message);
            }

            if (bundle.Length == 0)
            {
                return ContentSnapshotLoadResult.Fail(revision, "The content service returned an empty bundle.");
            }

            bundleHash = ContentHash.From(bundle);
        }

        ContentSnapshotReadResult decoded = await Task.Run(
            () => ContentBundleSnapshotReader.Read(bundle, _schemaHash, revision),
            ct).ConfigureAwait(false);

        if (!decoded.Success || decoded.Snapshot is null)
        {
            ContentSnapshotReadError error = decoded.Error!.Value;
            return ContentSnapshotLoadResult.Fail(revision, error.Code + ": " + error.Message);
        }

        ContentCacheResult cached = _cache.Store(revision, bundleHash, bundle);
        if (!cached.Success)
        {
            return ContentSnapshotLoadResult.Fail(
                revision,
                "The content cache rejected the bundle: " + cached.Status);
        }

        if (!_store.TryRead(revision, bundleHash, out _))
        {
            try
            {
                await _store.WriteAsync(revision, bundleHash, bundle, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return ContentSnapshotLoadResult.Fail(revision, exception.Message);
            }
        }

        return ContentSnapshotLoadResult.Ok(decoded.Snapshot, bundleHash);
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();
}

/// <summary>
/// Reads a content bundle from a local file.
/// </summary>
/// <remarks>
/// The offline host uses this loader so a single-player session needs no content service. The
/// <c>allowEmpty</c> constructor flag keeps the host runnable before a bundle is authored: it publishes the
/// empty snapshot so the client stack still starts, which is the documented W8-H placeholder until W2-I
/// ships local bundles.
/// </remarks>
public sealed class LocalContentSnapshotLoader : IContentSnapshotLoader
{
    private readonly string? _path;
    private readonly ContentHash _schemaHash;
    private readonly bool _allowEmpty;

    /// <summary>Creates the loader.</summary>
    /// <param name="path">The bundle path, or <see langword="null"/> for no local content.</param>
    /// <param name="schemaHash">The schema identity, or <see cref="ContentHash.Empty"/> to accept any.</param>
    /// <param name="allowEmpty">Whether a missing bundle yields the empty snapshot.</param>
    public LocalContentSnapshotLoader(string? path, ContentHash schemaHash, bool allowEmpty)
    {
        _path = string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);
        _schemaHash = schemaHash;
        _allowEmpty = allowEmpty;
    }

    /// <inheritdoc />
    public async Task<ContentSnapshotLoadResult> LoadAsync(
        ContentRevision revision,
        CancellationToken ct = default)
    {
        if (_path is not null && !File.Exists(_path))
        {
            return ContentSnapshotLoadResult.Fail(
                revision,
                "The configured local content bundle does not exist: " + _path);
        }

        if (_path is null)
        {
            if (_allowEmpty)
            {
                // A stable placeholder revision keeps an offline session reproducible across restarts: the
                // client and the embedded server must agree on the revision they exchange, and a fresh
                // random revision per process would make the character row and ZoneReady disagree.
                var revisionValue = revision.IsEmpty ? OfflineDefaults.ContentRevision : revision;
                var empty = new ContentSnapshot(
                    revisionValue,
                    ContentSchemaVersion.Current,
                    DefinitionSet.Empty,
                    MapCatalog.Empty,
                    AssetCatalog.Empty,
                    GameRules.Default,
                    LocalizationSet.Empty);

                return ContentSnapshotLoadResult.Ok(empty, ContentHash.FromUtf8("empty-content"));
            }

            return ContentSnapshotLoadResult.Fail(
                revision,
                "No local content bundle is configured. Set Client:Content:OfflineBundlePath.");
        }

        byte[] bundle;
        try
        {
            bundle = await File.ReadAllBytesAsync(_path, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return ContentSnapshotLoadResult.Fail(revision, exception.Message);
        }

        ContentHash bundleHash = ContentHash.From(bundle);
        ContentHash schemaHash = _schemaHash;
        if (schemaHash == ContentHash.Empty)
        {
            return ContentSnapshotLoadResult.Fail(
                revision,
                "A local bundle needs Client:Content:SchemaHash.");
        }

        ContentSnapshotReadResult decoded = await Task.Run(
            () => ContentBundleSnapshotReader.Read(bundle, schemaHash, revision),
            ct).ConfigureAwait(false);

        return decoded.Success && decoded.Snapshot is not null
            ? ContentSnapshotLoadResult.Ok(decoded.Snapshot, bundleHash)
            : ContentSnapshotLoadResult.Fail(
                revision,
                (decoded.Error?.Code.ToString() ?? "invalid") + ": " + decoded.Error?.Message);
    }
}

/// <summary>
/// Fetches content assets from the content service.
/// </summary>
/// <remarks>The fetcher is the network half of a manifest diff; it never touches the cache.</remarks>
public sealed class ContentServiceAssetFetcher : IContentAssetFetcher
{
    private readonly ContentServiceClient _client;

    /// <summary>Creates the fetcher.</summary>
    /// <param name="client">The content service client.</param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> is <see langword="null"/>.</exception>
    public ContentServiceAssetFetcher(ContentServiceClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> FetchAsync(ContentHash hash, CancellationToken ct)
    {
        using var stream = new MemoryStream();
        await _client.DownloadAssetAsync(hash, stream, ct).ConfigureAwait(false);
        return stream.ToArray();
    }
}
