using CryBits.Content.Catalogs;
using CryBits.Content.Format.Bundles;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Results;

namespace CryBits.Content.Store;

/// <summary>
/// Options for the filesystem content store.
/// </summary>
/// <remarks>
/// The root directory owns two content-addressed folders: <c>bundles/&lt;revision&gt;.cbz</c> and
/// <c>assets/&lt;sha256&gt;</c>. The root must not be shared with the game database or a live catalog.
/// </remarks>
public sealed class FileSystemContentStoreOptions
{
    /// <summary>The absolute or relative root directory of the store.</summary>
    public required string RootPath { get; init; }
}

/// <summary>
/// A filesystem, content-addressed implementation of the content store.
/// </summary>
/// <remarks>
/// <para>
/// Bundles are verified on every write and read: the format and section hashes are checked by the
/// bundle reader, the schema identity must match this build, and the revision inside the bundle must
/// match the requested revision. A write never replaces different bytes, so a revision identity is
/// immutable once stored.
/// </para>
/// <para>
/// Writes stage to a sibling temporary file and then move it into place without overwrite. Two
/// concurrent writers of the same revision therefore race on one atomic rename; the loser compares
/// the winner's bytes and reports idempotent success for identical content or a conflict otherwise.
/// </para>
/// <para>
/// The store is safe to use from multiple threads and processes. It holds no mutable state beyond the
/// resolved directories.
/// </para>
/// </remarks>
public sealed class FileSystemContentStore : IContentBundleStore, IContentAssetStore, IContentStoreMaintenance
{
    private readonly string _bundleDirectory;
    private readonly string _assetDirectory;

    /// <summary>Creates a filesystem store over a root directory.</summary>
    /// <param name="options">The store options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="FileSystemContentStoreOptions.RootPath"/> is blank.</exception>
    /// <exception cref="IOException">The store directories cannot be created.</exception>
    public FileSystemContentStore(FileSystemContentStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.RootPath);

        RootPath = Path.GetFullPath(options.RootPath);
        _bundleDirectory = Path.Combine(RootPath, "bundles");
        _assetDirectory = Path.Combine(RootPath, "assets");

        Directory.CreateDirectory(_bundleDirectory);
        Directory.CreateDirectory(_assetDirectory);
    }

    /// <summary>The resolved store root.</summary>
    public string RootPath { get; }

    /// <inheritdoc />
    public async Task<Result<ContentHash>> PutAsync(
        ContentRevision revision,
        ReadOnlyMemory<byte> bundle,
        CancellationToken ct)
    {
        if (revision.IsEmpty)
        {
            return Result<ContentHash>.Fail(
                ContentStoreErrors.InvalidArgumentError("A content revision must be non-empty."));
        }

        ct.ThrowIfCancellationRequested();

        if (bundle.IsEmpty)
        {
            return Result<ContentHash>.Fail(ContentStoreErrors.Invalid("The bundle is empty."));
        }

        var verification = VerifyBundle(bundle.Span, revision);
        if (verification.IsFailure)
        {
            return Result<ContentHash>.Fail(verification.Error);
        }

        var hash = ContentHash.From(bundle.Span);
        var path = BundlePath(revision);
        if (File.Exists(path))
        {
            return await CompareExistingAsync(path, bundle, hash, ct).ConfigureAwait(false);
        }

        try
        {
            await WriteAtomicAsync(path, bundle, ct).ConfigureAwait(false);
            return Result<ContentHash>.Ok(hash);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another writer won the race between the existence check and the move.
            return await CompareExistingAsync(path, bundle, hash, ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return Result<ContentHash>.Fail(ContentStoreErrors.Unreachable(exception.Message));
        }
    }

    /// <inheritdoc />
    public async Task<Result<ReadOnlyMemory<byte>>> GetAsync(ContentRevision revision, CancellationToken ct)
    {
        if (revision.IsEmpty)
        {
            return Result<ReadOnlyMemory<byte>>.Fail(
                ContentStoreErrors.InvalidArgumentError("A content revision must be non-empty."));
        }

        ct.ThrowIfCancellationRequested();

        try
        {
            var path = BundlePath(revision);
            if (!File.Exists(path))
            {
                return Result<ReadOnlyMemory<byte>>.Fail(MissingBundle(revision));
            }

            var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            var verification = VerifyBundle(bytes, revision);
            if (verification.IsFailure)
            {
                return Result<ReadOnlyMemory<byte>>.Fail(verification.Error);
            }

            return Result<ReadOnlyMemory<byte>>.Ok(bytes);
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return Result<ReadOnlyMemory<byte>>.Fail(ContentStoreErrors.Unreachable(exception.Message));
        }
    }

    /// <inheritdoc />
    public Task<bool> ExistsAsync(ContentRevision revision, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(!revision.IsEmpty && File.Exists(BundlePath(revision)));
    }

    /// <inheritdoc />
    public Task<Result> DeleteAsync(ContentRevision revision, CancellationToken ct)
    {
        if (revision.IsEmpty)
        {
            return Task.FromResult(
                Result.Fail(ContentStoreErrors.InvalidArgumentError("A content revision must be non-empty.")));
        }

        ct.ThrowIfCancellationRequested();

        try
        {
            var path = BundlePath(revision);
            if (!File.Exists(path))
            {
                return Task.FromResult(Result.Fail(MissingBundle(revision)));
            }

            File.Delete(path);
            return Task.FromResult(Result.Ok());
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return Task.FromResult(Result.Fail(ContentStoreErrors.Unreachable(exception.Message)));
        }
    }

    /// <inheritdoc />
    public async Task<Result> PutAsync(
        ContentHash hash,
        ReadOnlyMemory<byte> content,
        CancellationToken ct)
    {
        if (hash == ContentHash.Empty)
        {
            return Result.Fail(ContentStoreErrors.InvalidArgumentError("An asset hash must be non-empty."));
        }

        ct.ThrowIfCancellationRequested();

        var actual = ContentHash.From(content.Span);
        if (actual != hash)
        {
            return Result.Fail(
                ContentStoreErrors.Hash(
                    FormattableString.Invariant(
                        $"The asset bytes hash to '{actual.ToHex()}', not the claimed '{hash.ToHex()}'.")));
        }

        var path = AssetPath(hash);
        if (File.Exists(path))
        {
            // The path is content-addressed, so the existing bytes are either identical or the file is
            // corrupt. Verify rather than assume.
            var existing = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            if (existing.AsSpan().SequenceEqual(content.Span))
            {
                return Result.Ok();
            }

            return Result.Fail(
                ContentStoreErrors.ConflictError(
                    FormattableString.Invariant(
                        $"The asset '{hash.ToHex()}' already exists with different bytes.")));
        }

        try
        {
            await WriteAtomicAsync(path, content, ct).ConfigureAwait(false);
            return Result.Ok();
        }
        catch (IOException) when (File.Exists(path))
        {
            var existing = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            return existing.AsSpan().SequenceEqual(content.Span)
                ? Result.Ok()
                : Result.Fail(
                    ContentStoreErrors.ConflictError(
                        FormattableString.Invariant(
                            $"The asset '{hash.ToHex()}' already exists with different bytes.")));
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return Result.Fail(ContentStoreErrors.Unreachable(exception.Message));
        }
    }

    /// <inheritdoc />
    public async Task<Result<ReadOnlyMemory<byte>>> GetAsync(ContentHash hash, CancellationToken ct)
    {
        if (hash == ContentHash.Empty)
        {
            return Result<ReadOnlyMemory<byte>>.Fail(
                ContentStoreErrors.InvalidArgumentError("An asset hash must be non-empty."));
        }

        ct.ThrowIfCancellationRequested();

        try
        {
            var path = AssetPath(hash);
            if (!File.Exists(path))
            {
                return Result<ReadOnlyMemory<byte>>.Fail(
                    ContentStoreErrors.Missing(
                        FormattableString.Invariant($"The asset '{hash.ToHex()}' does not exist.")));
            }

            var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            var actual = ContentHash.From(bytes);
            if (actual != hash)
            {
                return Result<ReadOnlyMemory<byte>>.Fail(
                    ContentStoreErrors.Hash(
                        FormattableString.Invariant(
                            $"The stored asset '{hash.ToHex()}' hashes to '{actual.ToHex()}'.")));
            }

            return Result<ReadOnlyMemory<byte>>.Ok(bytes);
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return Result<ReadOnlyMemory<byte>>.Fail(ContentStoreErrors.Unreachable(exception.Message));
        }
    }

    /// <inheritdoc />
    public Task<bool> ExistsAsync(ContentHash hash, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(hash != ContentHash.Empty && File.Exists(AssetPath(hash)));
    }

    /// <inheritdoc />
    public Task<Result> DeleteAsync(ContentHash hash, CancellationToken ct)
    {
        if (hash == ContentHash.Empty)
        {
            return Task.FromResult(
                Result.Fail(ContentStoreErrors.InvalidArgumentError("An asset hash must be non-empty.")));
        }

        ct.ThrowIfCancellationRequested();

        try
        {
            var path = AssetPath(hash);
            if (!File.Exists(path))
            {
                return Task.FromResult(
                    Result.Fail(
                        ContentStoreErrors.Missing(
                            FormattableString.Invariant($"The asset '{hash.ToHex()}' does not exist."))));
            }

            File.Delete(path);
            return Task.FromResult(Result.Ok());
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return Task.FromResult(Result.Fail(ContentStoreErrors.Unreachable(exception.Message)));
        }
    }

    /// <inheritdoc />
    public Task<Result<ContentStoreGarbageCollection>> CollectGarbageAsync(
        ContentRevision live,
        IEnumerable<ContentRevision> parents,
        int recentCount,
        IEnumerable<ContentHash>? referencedAssets,
        bool pruneAssets,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(parents);

        if (recentCount < 0)
        {
            return Task.FromResult(
                Result<ContentStoreGarbageCollection>.Fail(
                    ContentStoreErrors.InvalidArgumentError("The recent revision count cannot be negative.")));
        }

        if (pruneAssets && referencedAssets is null)
        {
            return Task.FromResult(
                Result<ContentStoreGarbageCollection>.Fail(
                    ContentStoreErrors.InvalidArgumentError(
                        "Asset pruning requires a complete retained reference set.")));
        }

        ct.ThrowIfCancellationRequested();

        try
        {
            return Task.FromResult(
                Result<ContentStoreGarbageCollection>.Ok(
                    CollectCore(live, parents, recentCount, referencedAssets, pruneAssets, ct)));
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return Task.FromResult(
                Result<ContentStoreGarbageCollection>.Fail(ContentStoreErrors.Unreachable(exception.Message)));
        }
    }

    private ContentStoreGarbageCollection CollectCore(
        ContentRevision live,
        IEnumerable<ContentRevision> parents,
        int recentCount,
        IEnumerable<ContentHash>? referencedAssets,
        bool pruneAssets,
        CancellationToken ct)
    {
        var keep = new HashSet<ContentRevision>();
        if (!live.IsEmpty)
        {
            keep.Add(live);
        }

        foreach (var parent in parents)
        {
            if (!parent.IsEmpty)
            {
                keep.Add(parent);
            }
        }

        var stored = ReadStoredRevisions();
        stored.Sort(static (left, right) =>
        {
            var result = right.LastWrite.CompareTo(left.LastWrite);
            return result != 0 ? result : right.Revision.CompareTo(left.Revision);
        });

        var additionalRecent = 0;
        foreach (var entry in stored)
        {
            if (additionalRecent >= recentCount)
            {
                break;
            }

            if (keep.Add(entry.Revision))
            {
                additionalRecent++;
            }
        }

        var bundlesRemoved = 0;
        foreach (var entry in stored)
        {
            ct.ThrowIfCancellationRequested();
            if (keep.Contains(entry.Revision))
            {
                continue;
            }

            File.Delete(BundlePath(entry.Revision));
            bundlesRemoved++;
        }

        var assetsRemoved = 0;
        if (pruneAssets && referencedAssets is not null)
        {
            var referenced = new HashSet<ContentHash>();
            foreach (var hash in referencedAssets)
            {
                if (hash != ContentHash.Empty)
                {
                    referenced.Add(hash);
                }
            }

            foreach (var hash in ReadStoredAssets())
            {
                ct.ThrowIfCancellationRequested();
                if (referenced.Contains(hash))
                {
                    continue;
                }

                File.Delete(AssetPath(hash));
                assetsRemoved++;
            }
        }

        return new ContentStoreGarbageCollection(bundlesRemoved, assetsRemoved);
    }

    private List<(ContentRevision Revision, DateTime LastWrite)> ReadStoredRevisions()
    {
        // UUIDv7 text order is not a reliable recency order through Guid.CompareTo, so retention uses
        // the bundle file's last write time and breaks ties on the revision value.
        var revisions = new List<(ContentRevision Revision, DateTime LastWrite)>();
        foreach (var path in Directory.EnumerateFiles(_bundleDirectory, "*.cbz"))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (Guid.TryParseExact(name, "N", out var value))
            {
                revisions.Add((new ContentRevision(value), File.GetLastWriteTimeUtc(path)));
            }
        }

        return revisions;
    }

    private List<ContentHash> ReadStoredAssets()
    {
        var hashes = new List<ContentHash>();
        foreach (var path in Directory.EnumerateFiles(_assetDirectory))
        {
            try
            {
                hashes.Add(ContentHash.Parse(Path.GetFileName(path)));
            }
            catch (FormatException)
            {
                // A stray file is not an asset; leave it for an operator to inspect.
            }
        }

        return hashes;
    }

    private async Task<Result<ContentHash>> CompareExistingAsync(
        string path,
        ReadOnlyMemory<byte> bundle,
        ContentHash hash,
        CancellationToken ct)
    {
        try
        {
            var existing = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            return existing.AsSpan().SequenceEqual(bundle.Span)
                ? Result<ContentHash>.Ok(hash)
                : Result<ContentHash>.Fail(
                    ContentStoreErrors.ConflictError(
                        "The revision already exists with different bundle bytes; revisions are immutable."));
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return Result<ContentHash>.Fail(ContentStoreErrors.Unreachable(exception.Message));
        }
    }

    private Result VerifyBundle(ReadOnlySpan<byte> bytes, ContentRevision revision)
    {
        var result = ContentBundleReader.Read(bytes, ContentSchemaIdentity.Compute(ContentSchemaVersion.Current));
        if (result.IsFailure)
        {
            var error = result.Error!.Value;
            var message = FormattableString.Invariant($"The bundle is invalid: {error.Message}");
            return Result.Fail(
                error.Code == ContentBundleErrorCode.SchemaMismatch
                    ? ContentStoreErrors.Schema(message)
                    : ContentStoreErrors.Invalid(message));
        }

        if (result.Bundle!.Revision != revision)
        {
            return Result.Fail(
                ContentStoreErrors.Invalid(
                    FormattableString.Invariant(
                        $"The bundle declares revision '{result.Bundle.Revision.Value:D}', not '{revision.Value:D}'.")));
        }

        return Result.Ok();
    }

    private async Task WriteAtomicAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(path)!;
        var temp = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Path.GetRandomFileName() + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: false);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private string BundlePath(ContentRevision revision) =>
        Path.Combine(_bundleDirectory, revision.Value.ToString("N") + ".cbz");

    private string AssetPath(ContentHash hash) =>
        Path.Combine(_assetDirectory, hash.ToHex());

    private static Error MissingBundle(ContentRevision revision) =>
        ContentStoreErrors.Missing(
            FormattableString.Invariant($"The bundle for revision '{revision.Value:D}' does not exist."));

    private static bool IsStorageFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or NotSupportedException;
}
