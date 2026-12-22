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
}
