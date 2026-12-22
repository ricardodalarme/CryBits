namespace CryBits.Networking.Abstractions;

/// <summary>
/// A transport endpoint that accepts inbound sessions.
/// </summary>
/// <remarks>
/// A listener owns no session state of its own beyond the accept queue; each accepted session is an
/// independent <see cref="ISessionChannel"/>.
/// </remarks>
public interface ITransportListener : IAsyncDisposable
{
    /// <summary>The address the listener is bound to.</summary>
    TransportAddress LocalAddress { get; }

    /// <summary>Waits for the next inbound session.</summary>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The accepted session.</returns>
    /// <exception cref="TransportException">
    /// The listener is closed (<see cref="TransportErrorCode.Closed"/>) or does not support the request
    /// (<see cref="TransportErrorCode.Unsupported"/>).
    /// </exception>
    ValueTask<ISessionChannel> AcceptAsync(CancellationToken ct);
}
