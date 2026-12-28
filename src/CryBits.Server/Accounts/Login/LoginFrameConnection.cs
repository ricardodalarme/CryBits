using System.Buffers;
using System.Buffers.Binary;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Server.Accounts.Login;

/// <summary>Stream framing for one TLS login connection.</summary>
/// <remarks>
/// Messages use the existing <see cref="FrameCodec"/> stream frames and the generated contracts. Reads
/// validate the declared length and CRC before decoding; a peer cannot make the reader allocate an
/// arbitrary buffer.
/// </remarks>
internal sealed class LoginFrameConnection
{
    private readonly Stream _stream;
    private uint _nextSequence;

    public LoginFrameConnection(Stream stream)
    {
        _stream = stream;
    }

    /// <summary>One decoded inbound frame.</summary>
    public readonly record struct InboundFrame(ushort MessageId, object Payload);

    /// <summary>Writes one control frame.</summary>
    /// <param name="messageId">The message id.</param>
    /// <param name="payload">The generated payload.</param>
    /// <param name="ct">Cancels the write.</param>
    public async ValueTask WriteAsync(ushort messageId, object payload, CancellationToken ct)
    {
        var body = new ArrayBufferWriter<byte>(256);
        if (!MessageRegistry.TryWrite(messageId, payload, body))
        {
            throw new InvalidOperationException("The login message could not be encoded.");
        }

        var writer = new ArrayBufferWriter<byte>(FrameCodec.StreamHeaderLength + body.WrittenCount + 8);
        FrameCodec.Write(
            writer,
            FrameCodec.CreateHeader(
                messageId,
                FrameFlags.None,
                MessageChannel.Control,
                _nextSequence++,
                body.WrittenSpan
            ),
            body.WrittenSpan
        );
        await _stream.WriteAsync(writer.WrittenMemory, ct).ConfigureAwait(false);
        await _stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Reads one framed and decoded control message.</summary>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>The decoded message, or <see langword="null"/> at end of stream or on malformed input.</returns>
    public async ValueTask<InboundFrame?> ReadAsync(CancellationToken ct)
    {
        var lengthPrefix = new byte[4];
        if (!await ReadExactOrEndAsync(lengthPrefix, ct).ConfigureAwait(false))
        {
            return null;
        }

        var payloadLength = BinaryPrimitives.ReadUInt32LittleEndian(lengthPrefix);
        if (payloadLength > FrameCodec.MaxControlPayloadLength)
        {
            return null;
        }

        var frame = new byte[FrameCodec.StreamHeaderLength + (int)payloadLength];
        lengthPrefix.CopyTo(frame, 0);
        if (!await ReadExactAsync(frame.AsMemory(4, FrameCodec.StreamHeaderLength - 4), ct).ConfigureAwait(false))
        {
            return null;
        }

        if (
            payloadLength > 0
            && !await ReadExactAsync(frame.AsMemory(FrameCodec.StreamHeaderLength, (int)payloadLength), ct)
                .ConfigureAwait(false)
        )
        {
            return null;
        }

        var read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
        if (!read.Success || read.Header.Channel != MessageChannel.Control)
        {
            return null;
        }

        if (
            !MessageRegistry.TryRead(
                read.Header.MessageId,
                frame.AsSpan(FrameCodec.StreamHeaderLength),
                out var decoded
            )
        )
        {
            return null;
        }

        return new InboundFrame(read.Header.MessageId, decoded!);
    }

    private async ValueTask<bool> ReadExactOrEndAsync(Memory<byte> destination, CancellationToken ct)
    {
        var total = 0;
        while (total < destination.Length)
        {
            var read = await _stream.ReadAsync(destination[total..], ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }

    private async ValueTask<bool> ReadExactAsync(Memory<byte> destination, CancellationToken ct)
    {
        var total = 0;
        while (total < destination.Length)
        {
            var read = await _stream.ReadAsync(destination[total..], ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }
}
