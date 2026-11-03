using CryBits.Client.Runtime.Content;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Client.Composition.Content;

/// <summary>
/// A file-backed mirror of the content cache, addressed by revision and SHA-256 hash.
/// </summary>
/// <remarks>
/// <para>
/// The store writes under the same <see cref="ContentCachePaths"/> layout the in-memory cache uses, so a
/// blob that survived one session is a verified hit in the next one. Writes are atomic: the payload is
/// written to a temporary file in the same revision directory and moved into place, so an interrupted
/// download can never leave a half-written file under a valid content address.
/// </para>
/// <para>
/// The store is a host-flow primitive (ADR-042). It performs file I/O only; it never activates a revision
/// and never reads a clock. <see cref="FlushAsync"/> completes any pending write, which is what the host's
/// shutdown order awaits before the transport closes.
/// </para>
/// </remarks>
public sealed class ContentFileStore : IDisposable
{
    /// <summary>The file extension of one stored blob.</summary>
    public const string BlobExtension = ".bin";

    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Task _pending = Task.CompletedTask;
    private Exception? _firstFailure;
    private long _writeOrdinal;
    private bool _disposed;

    /// <summary>Creates a store rooted at a directory.</summary>
    /// <param name="root">The cache directory; it is created on the first write.</param>
    /// <exception cref="ArgumentException"><paramref name="root"/> is blank.</exception>
    public ContentFileStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        _root = Path.GetFullPath(root);
    }

    /// <summary>The absolute root directory.</summary>
    public string Root => _root;

    /// <summary>The number of completed writes.</summary>
    public long Writes { get; private set; }

    /// <summary>The number of reads served from disk.</summary>
    public long Hits { get; private set; }

    /// <summary>Returns whether the store was flushed after its last write.</summary>
    public bool IsFlushed => _pending.IsCompleted && _firstFailure is null;

    /// <summary>Returns the absolute path of one blob.</summary>
    /// <param name="revision">The revision the blob belongs to.</param>
    /// <param name="hash">The blob identity.</param>
    /// <returns>The absolute path, using the platform separator.</returns>
    public string PathFor(ContentRevision revision, ContentHash hash) =>
        Path.Combine(
            _root,
            ContentCachePaths.For(revision, hash).Replace('/', Path.DirectorySeparatorChar) + BlobExtension);

    /// <summary>Reads a blob and verifies its identity.</summary>
    /// <param name="revision">The revision to read.</param>
    /// <param name="hash">The blob identity.</param>
    /// <param name="payload">The verified bytes, or empty on a miss.</param>
    /// <returns><see langword="true"/> when a verified blob was read.</returns>
    public bool TryRead(ContentRevision revision, ContentHash hash, out ReadOnlyMemory<byte> payload)
    {
        payload = ReadOnlyMemory<byte>.Empty;

        var path = PathFor(revision, hash);
        if (!File.Exists(path))
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (IOException)
        {
            return false;
        }

        if (ContentHash.From(bytes) != hash)
        {
            // A corrupted file must not be promoted into the in-memory cache. It is left in place for an
            // operator to inspect and is simply re-fetched.
            return false;
        }

        Hits++;
        payload = bytes;
        return true;
    }

    /// <summary>Reads a blob from any revision directory.</summary>
    /// <param name="hash">The blob identity.</param>
    /// <param name="payload">The verified bytes, or empty on a miss.</param>
    /// <returns><see langword="true"/> when a verified blob was read.</returns>
    /// <remarks>
    /// Content is content-addressed: the same hash names the same bytes in every revision. A manifest diff
    /// can therefore reuse a blob downloaded for an older revision without copying it, which is what makes
    /// the file store a persistent cache rather than a per-revision scratch directory.
    /// </remarks>
    public bool TryReadAnyRevision(ContentHash hash, out ReadOnlyMemory<byte> payload)
    {
        payload = ReadOnlyMemory<byte>.Empty;

        if (hash == ContentHash.Empty || !Directory.Exists(_root))
        {
            return false;
        }

        string[] revisionDirectories;
        try
        {
            revisionDirectories = Directory.GetDirectories(Path.Combine(_root, ContentCachePaths.Root));
        }
        catch (IOException)
        {
            return false;
        }

        Array.Sort(revisionDirectories, StringComparer.Ordinal);

        foreach (string revisionDirectory in revisionDirectories)
        {
            var candidate = Path.Combine(revisionDirectory, hash.ToHex() + BlobExtension);
            if (!File.Exists(candidate))
            {
                continue;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(candidate);
            }
            catch (IOException)
            {
                continue;
            }

            if (ContentHash.From(bytes) == hash)
            {
                Hits++;
                payload = bytes;
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads the first verified blob of one revision.</summary>
    /// <param name="revision">The revision to inspect.</param>
    /// <param name="hash">The blob identity that was read.</param>
    /// <param name="payload">The verified bytes, or empty on a miss.</param>
    /// <returns><see langword="true"/> when a verified blob was read.</returns>
    /// <remarks>
    /// A bundle store holds one blob per revision. This lookup lets the loader reuse a previously
    /// downloaded bundle before it opens a network transfer, and reports the content address so the cache
    /// can promote the same bytes.
    /// </remarks>
    public bool TryReadRevision(
        ContentRevision revision,
        out ContentHash hash,
        out ReadOnlyMemory<byte> payload)
    {
        hash = ContentHash.Empty;
        payload = ReadOnlyMemory<byte>.Empty;

        if (revision.IsEmpty)
        {
            return false;
        }

        var directory = Path.Combine(
            _root,
            ContentCachePaths.Root,
            revision.Value.ToString("N"));

        if (!Directory.Exists(directory))
        {
            return false;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(directory, "*" + BlobExtension);
        }
        catch (IOException)
        {
            return false;
        }

        Array.Sort(files, StringComparer.Ordinal);

        foreach (string file in files)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(file);
            }
            catch (IOException)
            {
                continue;
            }

            ContentHash computed = ContentHash.From(bytes);
            if (computed == ContentHash.Empty)
            {
                continue;
            }

            Hits++;
            hash = computed;
            payload = bytes;
            return true;
        }

        return false;
    }

    /// <summary>Writes a blob atomically.</summary>
    /// <param name="revision">The revision the blob belongs to; must not be empty.</param>
    /// <param name="hash">The blob identity; the payload is verified before it is written.</param>
    /// <param name="payload">The blob bytes.</param>
    /// <param name="ct">Cancels the write.</param>
    /// <returns>A task that completes when the blob is durable in the store.</returns>
    /// <exception cref="ArgumentException">The revision or hash is empty.</exception>
    /// <exception cref="InvalidOperationException">The payload does not hash to its identity.</exception>
    public Task WriteAsync(
        ContentRevision revision,
        ContentHash hash,
        ReadOnlyMemory<byte> payload,
        CancellationToken ct = default)
    {
        if (revision.IsEmpty)
        {
            throw new ArgumentException("A file-store entry needs a real content revision.", nameof(revision));
        }

        if (hash == ContentHash.Empty)
        {
            throw new ArgumentException("A file-store entry needs a real content hash.", nameof(hash));
        }

        if (ContentHash.From(payload.Span) != hash)
        {
            throw new InvalidOperationException("The payload does not hash to the identity it is written under.");
        }

        ObjectDisposedException.ThrowIf(_disposed, this);

        var path = PathFor(revision, hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // A process-local ordinal is unique and deterministic; unlike a random GUID it does not consume a
        // banned source in target code and is enough because writes are serialized by the gate.
        var temporary = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{path}.{Environment.ProcessId}.{Interlocked.Increment(ref _writeOrdinal)}.tmp");

        var task = WriteCoreAsync(temporary, path, payload, ct);
        _pending = task;
        return task;
    }

    /// <summary>Waits for every write issued so far to complete.</summary>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>A task that completes when the store is flushed.</returns>
    /// <remarks>
    /// A failure from any earlier write is surfaced here even when a later write succeeded: a shutdown that
    /// lost a blob must report the loss, not the last write's outcome.
    /// </remarks>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        await _pending.WaitAsync(ct).ConfigureAwait(false);

        if (_firstFailure is not null)
        {
            throw new IOException("A content file-store write failed earlier in the session.", _firstFailure);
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
        _gate.Dispose();
    }

    private async Task WriteCoreAsync(
        string temporary,
        string destination,
        ReadOnlyMemory<byte> payload,
        CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using (var stream = new FileStream(
                temporary,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                useAsync: true))
            {
                await stream.WriteAsync(payload, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(temporary, destination, overwrite: true);
            Writes++;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _firstFailure ??= exception;
            TryDelete(temporary);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Cleanup is best effort; the temporary file is never read as content.
        }
    }
}
