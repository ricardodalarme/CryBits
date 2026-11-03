using CryBits.Core.Hashing;
using System.Security.Cryptography;

namespace CryBits.Editors.Services;

/// <summary>
/// A read-only stream that hashes every byte it forwards.
/// </summary>
/// <remarks>
/// Publish streams asset payloads to the content service without buffering them. Wrapping the payload in
/// this stream lets the upload verify that the bytes on the wire hash to the descriptor's
/// <see cref="ContentHash"/> even though the payload is never materialized twice.
/// </remarks>
internal sealed class HashingReadStream : Stream
{
    private readonly Stream _inner;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private bool _completed;

    /// <summary>Wraps a readable stream.</summary>
    /// <param name="inner">The stream to read and hash. It is not disposed by this wrapper.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inner"/> is <see langword="null"/>.</exception>
    internal HashingReadStream(Stream inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => throw new NotSupportedException("A hashing stream is not seekable.");

    /// <inheritdoc />
    public override long Position
    {
        get => throw new NotSupportedException("A hashing stream is not seekable.");
        set => throw new NotSupportedException("A hashing stream is not seekable.");
    }

    /// <summary>Returns the hash of every byte read so far.</summary>
    /// <returns>The digest as a <see cref="ContentHash"/>.</returns>
    /// <exception cref="InvalidOperationException">The digest was already read.</exception>
    internal ContentHash Complete()
    {
        ObjectDisposedException.ThrowIf(_completed, this);
        _completed = true;
        return ContentHash.Parse(Convert.ToHexString(_hash.GetHashAndReset()));
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = _inner.Read(buffer, offset, count);
        if (read > 0)
        {
            _hash.AppendData(buffer, offset, read);
        }

        return read;
    }

    /// <inheritdoc />
    public override int Read(Span<byte> buffer)
    {
        var read = _inner.Read(buffer);
        if (read > 0)
        {
            _hash.AppendData(buffer[..read]);
        }

        return read;
    }

    /// <inheritdoc />
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ReadAsyncCore(buffer, cancellationToken);

    /// <inheritdoc />
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) =>
        throw new NotSupportedException("A hashing stream is not seekable.");

    /// <inheritdoc />
    public override void SetLength(long value) =>
        throw new NotSupportedException("A hashing stream does not support writing.");

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("A hashing stream does not support writing.");

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hash.Dispose();
        }

        base.Dispose(disposing);
    }

    private async ValueTask<int> ReadAsyncCore(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read > 0)
        {
            _hash.AppendData(buffer.Span[..read]);
        }

        return read;
    }
}
