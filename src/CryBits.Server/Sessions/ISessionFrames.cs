using System.Buffers;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using WireAuthResult = CryBits.Networking.Messages.AuthResult;
using WireProtocolError = CryBits.Networking.Messages.ProtocolError;

namespace CryBits.Server.Sessions;

/// <summary>
/// The framed outbound seam of one session.
/// </summary>
/// <remarks>
/// <para>
/// Every control message the server originates crosses this seam. A payload is wrapped in a W5-C
/// <see cref="FrameCodec"/> stream frame with the schema-declared message id, the control channel, and a
/// per-channel monotonic sequence before it reaches the transport, so a peer can decode it exactly like
/// any other protocol message.
/// </para>
/// <para>
/// The seam keeps framing out of the session actor: the actor names the message and the seam owns the
/// header, sequence, and channel mapping.
/// </para>
/// </remarks>
public interface ISessionFrames
{
    /// <summary>Sends one framed <c>ProtocolError</c> on the control channel.</summary>
    /// <param name="code">Stable rejection code.</param>
    /// <param name="detail">Deterministic, non-sensitive detail.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    ValueTask SendProtocolErrorAsync(
        ProtocolErrorCode code,
        string detail,
        CancellationToken cancellationToken = default);

    /// <summary>Sends one framed <c>AuthResult</c> refusal on the control channel.</summary>
    /// <param name="errorCode">The rejection code carried in the result.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    ValueTask SendAuthResultRefusalAsync(ushort errorCode, CancellationToken cancellationToken = default);

    /// <summary>Sends one already-encoded protocol payload as a framed message.</summary>
    /// <param name="messageId">Stable generated message id declared by the schema.</param>
    /// <param name="channel">The logical channel the frame travels on.</param>
    /// <param name="payload">The encoded payload bytes.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    /// <remarks>
    /// W7-D/E use this for handshake responses, content notifications, and replication frames. The seam
    /// owns header, CRC, sequence, and channel routing.
    /// </remarks>
    ValueTask SendAsync(
        ushort messageId,
        MessageChannel channel,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default);

    /// <summary>Closes the transport session.</summary>
    /// <param name="reason">Why the session closes.</param>
    /// <param name="cancellationToken">Cancels the close.</param>
    /// <returns>A task that completes when the transport is closed.</returns>
    ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default);
}

/// <summary>
/// Frames server-originated messages before they reach the transport.
/// </summary>
/// <remarks>
/// The sequence counter is per <see cref="MessageChannel"/> and monotonic for the session lifetime. The
/// mapper is stateless apart from those counters, so one instance belongs to exactly one session.
/// </remarks>
public sealed class SessionFrames : ISessionFrames
{
    private readonly ISessionTransport _transport;
    private readonly uint[] _sequences = new uint[4];

    /// <summary>Creates the seam over one transport adapter.</summary>
    /// <param name="transport">The per-session outbound transport.</param>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/> is <see langword="null"/>.</exception>
    public SessionFrames(ISessionTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    /// <inheritdoc />
    public ValueTask SendProtocolErrorAsync(
        ProtocolErrorCode code,
        string detail,
        CancellationToken cancellationToken = default)
    {
        var message = new ProtocolRejection(code, detail).ToMessage();
        return SendPayloadAsync(
            CryBits.Networking.Messages.MessageIds.ProtocolError,
            MessageChannel.Control,
            writer => MessageRegistry.TryWrite(MessageIds.ProtocolError, message, writer),
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask SendAuthResultRefusalAsync(
        ushort errorCode,
        CancellationToken cancellationToken = default)
    {
        // The schema declares a fixed eight-slot character list; a refusal carries eight empty slots.
        var characters = new CharacterSummary[8];
        for (var slot = 0; slot < characters.Length; slot++)
        {
            characters[slot] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        var message = new WireAuthResult(Guid.Empty, [.. characters], errorCode);
        return SendPayloadAsync(
            CryBits.Networking.Messages.MessageIds.AuthResult,
            MessageChannel.Control,
            writer => MessageRegistry.TryWrite(MessageIds.AuthResult, message, writer),
            cancellationToken);
    }

    /// <summary>Sends one already-encoded payload as a framed control message.</summary>
    /// <param name="messageId">Stable generated message id.</param>
    /// <param name="channel">Declared message channel.</param>
    /// <param name="payload">Payload bytes.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="payload"/> is <see langword="null"/>.</exception>
    public ValueTask SendAsync(
        ushort messageId,
        MessageChannel channel,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        var sequence = NextSequence(channel);
        var writer = new ArrayBufferWriter<byte>(FrameCodec.StreamHeaderLength + payload.Length);
        FrameCodec.Write(
            writer,
            FrameCodec.CreateHeader(messageId, FrameFlags.None, channel, sequence, payload.Span),
            payload.Span);

        return _transport.SendAsync(
            writer.WrittenMemory,
            (ChannelKind)(byte)channel,
            DeliveryMode.ReliableOrdered,
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default) =>
        _transport.CloseAsync(reason, cancellationToken);

    private uint NextSequence(MessageChannel channel)
    {
        var index = (int)channel;
        if ((uint)index >= (uint)_sequences.Length)
        {
            index = 0;
        }

        return unchecked((uint)Interlocked.Increment(ref _sequences[index]) - 1);
    }

    private ValueTask SendPayloadAsync(
        ushort messageId,
        MessageChannel channel,
        Action<IBufferWriter<byte>> writePayload,
        CancellationToken cancellationToken)
    {
        var payload = new ArrayBufferWriter<byte>(64);
        writePayload(payload);
        return SendAsync(messageId, channel, payload.WrittenMemory, cancellationToken);
    }
}
