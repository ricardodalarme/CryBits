using System.Buffers;
using System.Buffers.Binary;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Client.Login;

/// <summary>Stream framing for one client TLS login connection.</summary>
internal sealed class ClientLoginFrames
{
    private readonly Stream _stream;
    private uint _nextSequence;

    public ClientLoginFrames(Stream stream)
    {
        _stream = stream;
    }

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

    public async ValueTask<(ushort MessageId, object Payload)?> ReadAsync(CancellationToken ct)
    {
        var prefix = new byte[4];
        if (!await ReadExactAsync(prefix, ct).ConfigureAwait(false))
        {
            return null;
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(prefix);
        if (length > FrameCodec.MaxControlPayloadLength)
        {
            return null;
        }

        var frame = new byte[FrameCodec.StreamHeaderLength + (int)length];
        prefix.CopyTo(frame, 0);
        if (!await ReadExactAsync(frame.AsMemory(4, FrameCodec.StreamHeaderLength - 4), ct).ConfigureAwait(false))
        {
            return null;
        }

        if (
            length > 0
            && !await ReadExactAsync(frame.AsMemory(FrameCodec.StreamHeaderLength, (int)length), ct)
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

        return (read.Header.MessageId, decoded!);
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
