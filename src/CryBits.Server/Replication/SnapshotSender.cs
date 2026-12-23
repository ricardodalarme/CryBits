using CryBits.Networking.Abstractions;
using CryBits.Networking.Commands;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;
using CryBits.Server.Sessions;

namespace CryBits.Server.Replication;

/// <summary>
/// Sends built snapshots and keyframe responses across the session seams.
/// </summary>
/// <remarks>
/// <para>
/// A plain snapshot is one complete payload on <see cref="ChannelKind.Snapshots"/> (ADR-039a/ADR-075):
/// it is not fragmented, not framed twice, and carries its own <c>snapshot_seq</c> in the W5-D header.
/// When the transport carries unreliable snapshots, steady-state deltas use
/// <see cref="DeliveryMode.UnreliableSequenced"/> so one lost packet costs one update and never delays
/// later snapshots; a transport without datagrams keeps them reliable ordered.
/// </para>
/// <para>
/// A keyframe (the first view of a session or a map warp) is sent reliably on the bulk channel as the
/// generated keyframe response, so the client receives a full map view without loss. A keyframe response
/// to a client request is also the declared generated message <c>10</c>, so it travels framed through
/// <see cref="ISessionFrames"/>, which owns the single per-channel sequence authority.
/// </para>
/// <para>
/// The sender never waits for a client and never queues a backlog. The transport keeps at most one
/// pending snapshot payload per session and replaces it with the newest one, so awaiting
/// <see cref="SendAsync"/> completes when the payload is queued, not when the client acknowledged it.
/// The tick calls the sender fire-and-forget; a saturated client simply receives fewer snapshots.
/// </para>
/// <para>
/// A keyframe request is always answered: when the builder cannot produce a keyframe, the sender frames
/// a <c>ProtocolError</c> with a deterministic detail instead of staying silent.
/// </para>
/// </remarks>
public sealed class SnapshotSender
{
    private readonly ISessionFrames _frames;
    private readonly ISessionTransport _snapshots;

    /// <summary>Creates the sender over one session's outbound seams.</summary>
    /// <param name="frames">The framed control/bulk seam that owns the per-channel sequences.</param>
    /// <param name="snapshots">The snapshot-channel transport seam.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public SnapshotSender(ISessionFrames frames, ISessionTransport snapshots)
    {
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
    }

    /// <summary>Sends one built snapshot when it carries a payload.</summary>
    /// <param name="result">The builder outcome.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when a payload was queued.</returns>
    /// <remarks>
    /// A skipped, invariant, or empty result sends nothing: the next snapshot supersedes it, and a
    /// failed build must not become an empty delta the client would acknowledge as a baseline.
    /// </remarks>
    public ValueTask<bool> SendAsync(
        in SnapshotBuildResult result,
        CancellationToken cancellationToken = default)
    {
        if (!result.HasPayload)
        {
            return ValueTask.FromResult(false);
        }

        DeliveryMode delivery = _snapshots.SupportsUnreliableSnapshots
            ? DeliveryMode.UnreliableSequenced
            : DeliveryMode.ReliableOrdered;
        var send = _snapshots.SendAsync(
            result.Payload,
            ChannelKind.Snapshots,
            delivery,
            cancellationToken);

        return delivery == DeliveryMode.UnreliableSequenced
            ? SendReliablyIfTooBigAsync(send, result, cancellationToken)
            : CompleteAsync(send);
    }

    // A player's own private state is never deferred, so one delta can outgrow a packet. Dropping it would
    // freeze that client: every later delta repeats it until it is acknowledged.
    private async ValueTask<bool> SendReliablyIfTooBigAsync(
        ValueTask send,
        SnapshotBuildResult result,
        CancellationToken cancellationToken)
    {
        try
        {
            return await CompleteAsync(send).ConfigureAwait(false);
        }
        catch (TransportException exception) when (exception.TransportErrorValue.Code == TransportErrorCode.Unsupported)
        {
            return await SendOnBulkAsync(result, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Whether keyframes go to this observer on a reliable lane apart from the lossy snapshots.</summary>
    public bool KeyframesAreReliable => _snapshots.SupportsUnreliableSnapshots;

    /// <summary>Sends a keyframe over the reliable bulk channel when the snapshot lane can lose payloads.</summary>
    /// <param name="result">The keyframe the builder produced.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when a payload was queued.</returns>
    /// <remarks>
    /// A transport that can lose snapshots would otherwise lose a whole map view on one dropped packet,
    /// so a keyframe (the first view and a map warp) is carried reliably as the generated keyframe response
    /// (message <c>10</c>) on the bulk channel. A transport without unreliable snapshots keeps the snapshot
    /// channel path, which is already reliable and coalesced.
    /// </remarks>
    public ValueTask<bool> SendKeyframeAsync(
        in SnapshotBuildResult result,
        CancellationToken cancellationToken = default)
    {
        if (!result.HasPayload || !result.IsKeyframe || !_snapshots.SupportsUnreliableSnapshots)
        {
            return SendAsync(result, cancellationToken);
        }

        return SendOnBulkAsync(result, cancellationToken);
    }

    // The keyframe response message carries any snapshot payload reliably.
    private ValueTask<bool> SendOnBulkAsync(in SnapshotBuildResult result, CancellationToken cancellationToken)
    {
        if (result.Zone.IsEmpty)
        {
            return ValueTask.FromResult(false);
        }

        var response = new KeyframeResponse(result.Zone.Value, result.SnapshotSequence, result.Payload);
        if (!GameplayEventSender.Instance.TryEncodeKeyframe(
                GameplayMessageIds.KeyframeResponse,
                response,
                out ReadOnlyMemory<byte> payload,
                out _))
        {
            return ValueTask.FromResult(false);
        }

        ValueTask send = _frames.SendAsync(
            GameplayMessageIds.KeyframeResponse,
            GameplayChannels.KeyframeResponse,
            payload,
            cancellationToken);
        return CompleteAsync(send);
    }

    /// <summary>Sends one keyframe response, or frames the structured error it carries.</summary>
    /// <param name="result">The keyframe outcome.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    /// <remarks>
    /// <para>
    /// A paced request never reaches the error branch: the builder answers it with the cached payload, so
    /// a benign client retry cannot become a protocol error. <c>ProtocolError</c> is reserved for a
    /// genuinely malformed request, a zone the session does not observe, or a server-side failure it must
    /// surface.
    /// </para>
    /// <para>
    /// A duplicate answer on the same tick is not queued twice: the reliable ordered channel already holds
    /// the identical keyframe, so the client will receive it without a second frame.
    /// </para>
    /// </remarks>
    public ValueTask SendKeyframeResponseAsync(
        in KeyframeResponseResult result,
        CancellationToken cancellationToken = default)
    {
        if (!result.Success)
        {
            ProtocolErrorCode code = result.ErrorCode switch
            {
                KeyframeResponseErrorCode.MalformedRequest => ProtocolErrorCode.BadFrame,
                KeyframeResponseErrorCode.ZoneMismatch => ProtocolErrorCode.InvalidState,
                _ => ProtocolErrorCode.Internal,
            };

            return _frames.SendProtocolErrorAsync(code, result.Detail, cancellationToken);
        }

        if (result.AlreadySentThisTick)
        {
            return ValueTask.CompletedTask;
        }

        return _frames.SendAsync(
            GameplayMessageIds.KeyframeResponse,
            GameplayChannels.KeyframeResponse,
            result.Payload,
            cancellationToken);
    }

    private static async ValueTask<bool> CompleteAsync(ValueTask send)
    {
        await send.ConfigureAwait(false);
        return true;
    }
}
