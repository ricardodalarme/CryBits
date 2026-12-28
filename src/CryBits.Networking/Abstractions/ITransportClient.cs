namespace CryBits.Networking.Abstractions;

/// <summary>
/// A transport endpoint that opens outbound sessions.
/// </summary>
public interface ITransportClient : IAsyncDisposable
{
    /// <summary>Opens a session to <paramref name="address"/>.</summary>
    /// <param name="address">The listener address to connect to.</param>
    /// <param name="ct">Cancels the connection attempt.</param>
    /// <returns>The connected session.</returns>
    /// <exception cref="TransportException">
    /// Nothing is listening at the address (<see cref="TransportErrorCode.Unsupported"/>) or the client
    /// is closed (<see cref="TransportErrorCode.Closed"/>).
    /// </exception>
    ValueTask<ISessionChannel> ConnectAsync(TransportAddress address, CancellationToken ct);

    /// <summary>
    /// Opens an encrypted session to <paramref name="address"/> using a connect token from the login
    /// endpoint.
    /// </summary>
    /// <param name="address">The game listener address.</param>
    /// <param name="credential">The single-use token and the two root keys.</param>
    /// <param name="ct">Cancels the connect and token handshake.</param>
    /// <returns>The established encrypted session with verified claims.</returns>
    /// <remarks>
    /// The default implementation refuses with <see cref="TransportErrorCode.Unsupported"/>; only a
    /// transport that implements token admission can accept a secure credential.
    /// </remarks>
    ValueTask<ISessionChannel> ConnectSecureAsync(
        TransportAddress address,
        ConnectTokenCredential credential,
        CancellationToken ct
    ) =>
        throw new TransportException(
            new TransportError(
                TransportErrorCode.Unsupported,
                "This transport does not support encrypted connect-token sessions."
            )
        );
}
