using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using CryBits.Core.Ids;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Encodes and decodes keyframe requests and responses.
/// </summary>
/// <remarks>
/// <para>
/// A request is <c>uuid zone_id, u32 last_snapshot_seq</c> and travels on the
/// control channel. A response is <c>uuid zone_id, u32 snapshot_seq,
/// u32 payload_length, payload</c> and travels reliably on the bulk channel.
/// </para>
/// <para>
/// A response must still fit one reliable frame after its 24-byte header, so the
/// effective keyframe payload is <see cref="MaxKeyframeBytes"/>
/// (<see cref="FrameCodec.MaxPayloadLength"/> minus <see cref="ResponseHeaderSize"/>).
/// </para>
/// <para>
/// Decoding never throws for malformed input and validates every declared length
/// before it materializes a payload buffer. Encoding throws
/// <see cref="ArgumentException"/> for an inconsistent caller-supplied value.
/// </para>
/// </remarks>
public static class KeyframeCodec
{
    /// <summary>Size of an encoded request in bytes.</summary>
    public const int RequestSize = 20;

    /// <summary>Size of the fixed part of an encoded response in bytes.</summary>
    public const int ResponseHeaderSize = 24;

    /// <summary>
    /// Largest keyframe payload a response may carry: the reliable-frame payload
    /// limit minus the response header (<see cref="FrameCodec.MaxPayloadLength"/>
    /// - <see cref="ResponseHeaderSize"/>).
    /// </summary>
    public const int MaxKeyframeBytes = FrameCodec.MaxPayloadLength - ResponseHeaderSize;

    /// <summary>Encodes one keyframe request.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="request">Request to encode.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    public static void WriteRequest(IBufferWriter<byte> writer, in KeyframeRequestData request)
    {
        ArgumentNullException.ThrowIfNull(writer);

        var destination = writer.GetSpan(RequestSize);
        if (!request.Zone.Value.TryWriteBytes(destination[..16]))
        {
            throw new ArgumentException("The zone identity could not be encoded.", nameof(request));
        }

        BinaryPrimitives.WriteUInt32LittleEndian(destination[16..], request.LastSnapshotSequence);
        writer.Advance(RequestSize);
    }

    /// <summary>Decodes one keyframe request.</summary>
    /// <param name="payload">Request bytes, exactly as encoded.</param>
    /// <returns>The decoded request or a structured failure. Never throws for malformed input.</returns>
    public static KeyframeRequestReadResult ReadRequest(ReadOnlySequence<byte> payload)
    {
        if (payload.Length < RequestSize)
        {
            return new KeyframeRequestReadResult(
                false,
                default,
                new SnapshotError(
                    SnapshotErrorCode.TruncatedPayload,
                    "A keyframe request needs "
                        + RequestSize.ToString(CultureInfo.InvariantCulture)
                        + " byte(s) but the payload carries "
                        + payload.Length.ToString(CultureInfo.InvariantCulture)
                        + "."
                )
            );
        }

        if (payload.Length > RequestSize)
        {
            return new KeyframeRequestReadResult(
                false,
                default,
                new SnapshotError(
                    SnapshotErrorCode.TrailingBytes,
                    "The keyframe request ends after "
                        + RequestSize.ToString(CultureInfo.InvariantCulture)
                        + " byte(s) but the payload carries "
                        + payload.Length.ToString(CultureInfo.InvariantCulture)
                        + "."
                )
            );
        }

        var span = payload.IsSingleSegment ? payload.FirstSpan : payload.ToArray();
        var zone = new ZoneId(new Guid(span[..16]));
        var last = BinaryPrimitives.ReadUInt32LittleEndian(span[16..]);
        return new KeyframeRequestReadResult(true, new KeyframeRequestData(zone, last), null);
    }

    /// <summary>Encodes one keyframe response.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="response">Response to encode.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The payload exceeds <see cref="MaxKeyframeBytes"/>.</exception>
    public static void WriteResponse(IBufferWriter<byte> writer, in KeyframeResponseData response)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (response.Payload.Length > MaxKeyframeBytes)
        {
            throw new ArgumentException(
                "The keyframe payload exceeds the "
                    + MaxKeyframeBytes.ToString(CultureInfo.InvariantCulture)
                    + "-byte limit.",
                nameof(response)
            );
        }

        var total = ResponseHeaderSize + response.Payload.Length;
        var destination = writer.GetSpan(total);
        if (!response.Zone.Value.TryWriteBytes(destination[..16]))
        {
            throw new ArgumentException("The zone identity could not be encoded.", nameof(response));
        }

        BinaryPrimitives.WriteUInt32LittleEndian(destination[16..], response.SnapshotSequence);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[20..], (uint)response.Payload.Length);
        response.Payload.Span.CopyTo(destination[ResponseHeaderSize..]);
        writer.Advance(total);
    }

    /// <summary>Decodes one keyframe response.</summary>
    /// <param name="payload">Response bytes, exactly as encoded.</param>
    /// <returns>The decoded response or a structured failure. Never throws for malformed input.</returns>
    /// <remarks>
    /// Every length is validated against the outer payload length and
    /// <see cref="MaxKeyframeBytes"/> before the body is copied, so an oversize or
    /// inconsistent response never allocates a payload buffer.
    /// </remarks>
    public static KeyframeResponseReadResult ReadResponse(ReadOnlySequence<byte> payload)
    {
        if (payload.Length < ResponseHeaderSize)
        {
            return new KeyframeResponseReadResult(
                false,
                default,
                new SnapshotError(
                    SnapshotErrorCode.TruncatedPayload,
                    "A keyframe response needs "
                        + ResponseHeaderSize.ToString(CultureInfo.InvariantCulture)
                        + " byte(s) but the payload carries "
                        + payload.Length.ToString(CultureInfo.InvariantCulture)
                        + "."
                )
            );
        }

        if (payload.Length > ResponseHeaderSize + MaxKeyframeBytes)
        {
            return new KeyframeResponseReadResult(
                false,
                default,
                new SnapshotError(
                    SnapshotErrorCode.OversizeKeyframe,
                    "The keyframe response carries "
                        + payload.Length.ToString(CultureInfo.InvariantCulture)
                        + " byte(s), exceeding the "
                        + (ResponseHeaderSize + MaxKeyframeBytes).ToString(CultureInfo.InvariantCulture)
                        + "-byte encoded limit."
                )
            );
        }

        Span<byte> header = stackalloc byte[ResponseHeaderSize];
        payload.Slice(0, ResponseHeaderSize).CopyTo(header);
        var zone = new ZoneId(new Guid(header[..16]));
        var sequence = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
        var actual = payload.Length - ResponseHeaderSize;

        if (length > MaxKeyframeBytes)
        {
            return new KeyframeResponseReadResult(
                false,
                default,
                new SnapshotError(
                    SnapshotErrorCode.OversizeKeyframe,
                    "The keyframe declares "
                        + length.ToString(CultureInfo.InvariantCulture)
                        + " byte(s), exceeding the "
                        + MaxKeyframeBytes.ToString(CultureInfo.InvariantCulture)
                        + "-byte limit."
                )
            );
        }

        if (length != actual)
        {
            var code = length < actual ? SnapshotErrorCode.TrailingBytes : SnapshotErrorCode.TruncatedPayload;
            return new KeyframeResponseReadResult(
                false,
                default,
                new SnapshotError(
                    code,
                    "The keyframe declares "
                        + length.ToString(CultureInfo.InvariantCulture)
                        + " payload byte(s) but carries "
                        + actual.ToString(CultureInfo.InvariantCulture)
                        + "."
                )
            );
        }

        var body = payload.Slice(ResponseHeaderSize);
        var bytes = body.IsSingleSegment ? body.FirstSpan.ToArray() : body.ToArray();
        return new KeyframeResponseReadResult(true, new KeyframeResponseData(zone, sequence, bytes), null);
    }

    /// <summary>Returns the channel a keyframe request is routed on.</summary>
    /// <remarks>
    /// The declared channel comes from the generated message table; <c>9</c> is
    /// the keyframe request on the control channel.
    /// </remarks>
    public static MessageChannel RequestChannel => SnapshotChannels.KeyframeRequest;

    /// <summary>Returns the channel a keyframe response is routed on.</summary>
    /// <remarks>
    /// The declared channel comes from the generated message table; <c>10</c> is
    /// the keyframe response on the bulk channel so a full zone snapshot can
    /// travel in one reliable frame.
    /// </remarks>
    public static MessageChannel ResponseChannel => SnapshotChannels.KeyframeResponse;
}
