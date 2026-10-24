// The fixture talks to System.Net.Quic directly, which is annotated with OS platform support.
#pragma warning disable CA1416

using CryBits.Net.Abstractions;
using CryBits.Net.Quic;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// A connected QUIC client and server, plus the listener and certificate they use.
/// </summary>
internal sealed class QuicTestFixture : IAsyncDisposable
{
    private readonly QuicTestCertificate _certificate;
    private readonly QuicTransportListener _listener;
    private readonly QuicTransportClient _client;

    private QuicTestFixture(
        QuicTestCertificate certificate,
        QuicTransportListener listener,
        QuicTransportClient client,
        QuicSessionChannel clientSession,
        QuicSessionChannel serverSession)
    {
        _certificate = certificate;
        _listener = listener;
        _client = client;
        ClientSession = clientSession;
        ServerSession = serverSession;
    }

    /// <summary>The connected client endpoint.</summary>
    public QuicSessionChannel ClientSession { get; }

    /// <summary>The accepted server endpoint.</summary>
    public QuicSessionChannel ServerSession { get; }

    /// <summary>The listener that accepted the session.</summary>
    public QuicTransportListener Listener => _listener;

    /// <summary>Connects and accepts one session.</summary>
    /// <param name="listenerOptions">The listener options, or the test defaults.</param>
    /// <param name="clientOptions">The client options, or the test defaults.</param>
    /// <param name="configureListener">
    /// Builds listener options from the fixture's certificate, for a test that needs to tune the listener
    /// while keeping the certificate the fixture presents.
    /// </param>
    /// <param name="configureClient">
    /// Builds client options from the fixture's certificate, for a test that needs a pin or validator
    /// tied to the certificate the listener actually presents.
    /// </param>
    public static async Task<QuicTestFixture> CreateAsync(
        QuicTransportOptions? listenerOptions = null,
        QuicTransportOptions? clientOptions = null,
        Func<QuicTestCertificate, QuicTransportOptions>? configureListener = null,
        Func<QuicTestCertificate, QuicTransportOptions>? configureClient = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var certificate = QuicTestCertificate.Create();
        var listener = await QuicTransportListener.ListenAsync(
            configureListener?.Invoke(certificate) ?? listenerOptions ?? QuicTestOptions.Listener(certificate),
            cancellationToken);

        var client = new QuicTransportClient(
            configureClient?.Invoke(certificate) ?? clientOptions ?? QuicTestOptions.Client(certificate));

        try
        {
            var clientSession = (QuicSessionChannel)await client.ConnectAsync(listener.LocalAddress, cancellationToken);
            var serverSession = (QuicSessionChannel)await listener.AcceptAsync(cancellationToken);

            return new QuicTestFixture(certificate, listener, client, clientSession, serverSession);
        }
        catch
        {
            await client.DisposeAsync();
            await listener.DisposeAsync();
            certificate.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await ClientSession.CloseAsync(TransportCloseReason.Normal);
        await ServerSession.CloseAsync(TransportCloseReason.Normal);
        await _client.DisposeAsync();
        await _listener.DisposeAsync();
        _certificate.Dispose();
    }
}
