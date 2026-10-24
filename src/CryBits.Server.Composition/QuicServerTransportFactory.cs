using CryBits.Net.Abstractions;
using CryBits.Net.Quic;
using CryBits.Server.Options;

namespace CryBits.Server.Composition;

/// <summary>
/// Creates the inbound transport listener.
/// </summary>
/// <remarks>
/// The factory is lazy so resolving the runtime graph never binds a socket or loads a certificate. A
/// test substitutes a loopback or fake listener without touching the QUIC stack.
/// </remarks>
public interface IServerTransportFactory
{
    /// <summary>Creates the listener.</summary>
    /// <param name="cancellationToken">Cancels the bind.</param>
    /// <returns>The bound listener.</returns>
    ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Binds a QUIC listener from typed server options.
/// </summary>
/// <remarks>
/// A missing or invalid certificate fails startup at the bind, never on the first connection. The
/// certificate password is passed to the certificate loader only.
/// </remarks>
public sealed class QuicServerTransportFactory : IServerTransportFactory
{
    private readonly QuicTransportOptions _options;

    /// <summary>Creates the factory.</summary>
    /// <param name="options">The QUIC listener settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public QuicServerTransportFactory(QuicServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = new QuicTransportOptions
        {
            ListenHost = options.ListenHost,
            ListenPort = options.ListenPort,
            CertificatePath = options.CertificatePath,
            CertificatePassword = options.CertificatePassword,
            CertificateThumbprint = options.CertificateThumbprint,
            Alpn = options.Alpn,
            IdleTimeoutSeconds = options.IdleTimeoutSeconds,
            MaxBidirectionalStreams = options.MaxBidirectionalStreams,
            ShutdownDrainSeconds = options.ShutdownDrainSeconds,
            EnableDatagrams = false,
        };
    }

    /// <inheritdoc />
    public async ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken) =>
        await QuicTransportListener.ListenAsync(_options, cancellationToken).ConfigureAwait(false);
}
