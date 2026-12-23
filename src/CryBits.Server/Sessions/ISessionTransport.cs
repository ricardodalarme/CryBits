using CryBits.Networking.Abstractions;

namespace CryBits.Server.Sessions;

/// <summary>
/// The outbound side of one session.
/// </summary>
/// <remarks>
/// The session actor writes through this seam and never touches a transport directly. A test supplies a
/// recording fake to assert the close-once and protocol-error rules.
/// </remarks>
public interface ISessionTransport
{
    /// <summary>Queues one payload.</summary>
    /// <param name="payload">The payload bytes.</param>
    /// <param name="channel">The logical channel.</param>
    /// <param name="delivery">The delivery guarantee.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>A task that completes when the payload is queued.</returns>
    ValueTask SendAsync(
        ReadOnlyMemory<byte> payload,
        ChannelKind channel,
        DeliveryMode delivery,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether <see cref="ChannelKind.Snapshots"/> can carry unreliable snapshot payloads on this
    /// transport. A transport without datagrams sends snapshots on the reliable ordered lane instead.
    /// </summary>
    bool SupportsUnreliableSnapshots => false;

    /// <summary>Closes the transport session.</summary>
    /// <param name="reason">Why the session closes.</param>
    /// <param name="cancellationToken">Cancels the close.</param>
    /// <returns>A task that completes when the transport is closed.</returns>
    ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default);
}

/// <summary>
/// Adapts an <see cref="ISessionChannel"/> to the session actor's outbound seam.
/// </summary>
/// <remarks>
/// Closing is idempotent: the actor may close after a transport already closed, and neither call throws.
/// </remarks>
public sealed class SessionChannelTransport : ISessionTransport
{
    private readonly ISessionChannel _channel;

    /// <summary>Creates the adapter.</summary>
    /// <param name="channel">The transport channel.</param>
    /// <exception cref="ArgumentNullException"><paramref name="channel"/> is <see langword="null"/>.</exception>
    public SessionChannelTransport(ISessionChannel channel)
    {
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
    }

    /// <inheritdoc />
    public bool SupportsUnreliableSnapshots => _channel.Capabilities.SupportsUnreliableSnapshots;

    /// <inheritdoc />
    public ValueTask SendAsync(
        ReadOnlyMemory<byte> payload,
        ChannelKind channel,
        DeliveryMode delivery,
        CancellationToken cancellationToken = default) =>
        _channel.SendAsync(payload, new SendOptions(channel, delivery), cancellationToken);

    /// <inheritdoc />
    public async ValueTask CloseAsync(
        SessionCloseReason reason,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _channel.CloseAsync(ToTransportReason(reason)).ConfigureAwait(false);
        }
        catch (TransportException)
        {
            // A close racing a transport failure has the same outcome: the session is gone.
        }
    }

    private static TransportCloseReason ToTransportReason(SessionCloseReason reason) =>
        reason switch
        {
            SessionCloseReason.ServerShutdown => TransportCloseReason.ServerShutdown,
            SessionCloseReason.ClientRequest => TransportCloseReason.Normal,
            SessionCloseReason.Timeout => TransportCloseReason.Timeout,
            _ => TransportCloseReason.Normal,
        };
}
