using CryBits.Content.Format.Serialization;

namespace CryBits.Content.Tests.Format;

/// <summary>Stream shapes used to exercise the reader's and writer's stream limits.</summary>
internal static class BundleTestStreams
{
    /// <summary>Wraps bytes in a stream that refuses seeking and reports no length.</summary>
    /// <param name="data">The bytes to serve.</param>
    /// <returns>A read-only, non-seekable stream over <paramref name="data"/>.</returns>
    internal static Stream NonSeekable(byte[] data) => new NonSeekableStream(data);

    /// <summary>A seekable stream that already reports more bytes than the bundle cap allows.</summary>
    /// <returns>
    /// A stream whose <see cref="Stream.Length"/> exceeds <see cref="ContentBundleFormat.MaxBundleLength"/>
    /// and whose <see cref="Stream.Read(Span{byte})"/> fails the test if it is ever called.
    /// </returns>
    /// <remarks>
    /// The reader must reject the input from the length alone, before it allocates or reads anything.
    /// </remarks>
    internal static OversizedSeekableStream OversizedSeekable() => new();

    /// <summary>A non-seekable stream that never ends and reports no length.</summary>
    /// <returns>A stream that yields a fixed byte pattern forever.</returns>
    /// <remarks>
    /// Used to prove the reader stops a stream that would pass the bundle cap, instead of buffering it
    /// without a bound. The bytes are meaningless: the read must fail on the length, not on content.
    /// </remarks>
    internal static Stream Endless() => new EndlessStream();

    /// <summary>A read-only, non-seekable stream over a byte array.</summary>
    private sealed class NonSeekableStream : Stream
    {
        private readonly MemoryStream _inner;

        internal NonSeekableStream(byte[] data) => _inner = new MemoryStream(data, writable: false);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => _inner.Read(buffer);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A seekable stream that reports a length above the bundle cap and refuses to be read.</summary>
    internal sealed class OversizedSeekableStream : Stream
    {
        private long _position;

        internal OversizedSeekableStream()
        {
        }

        /// <summary>Whether anything was read from this stream.</summary>
        internal bool ReadAttempted { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => ContentBundleFormat.MaxBundleLength + 1;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ReadAttempted = true;
            throw new InvalidOperationException("The reader must not read an oversized stream.");
        }

        public override int Read(Span<byte> buffer)
        {
            ReadAttempted = true;
            throw new InvalidOperationException("The reader must not read an oversized stream.");
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => _position = offset;

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A non-seekable stream with no end and no length.</summary>
    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            buffer.AsSpan(offset, count).Fill(0xA5);
            return count;
        }

        public override int Read(Span<byte> buffer)
        {
            buffer.Fill(0xA5);
            return buffer.Length;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
