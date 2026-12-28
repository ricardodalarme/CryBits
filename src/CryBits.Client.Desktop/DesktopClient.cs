using CryBits.Client.Connection;
using CryBits.Client.Desktop.SinglePlayer;
using CryBits.Client.Login;
using CryBits.Client.Session;
using CryBits.Client.Startup;

namespace CryBits.Client.Desktop;

/// <summary>A client started from the command line, with the server it started when it plays alone.</summary>
public sealed class DesktopClient : IAsyncDisposable
{
    private DesktopClient(ClientGraph client, LocalServer? localServer)
    {
        Client = client;
        LocalServer = localServer;
    }

    /// <summary>The client.</summary>
    public ClientGraph Client { get; }

    /// <summary>The single-player server this client started, if any.</summary>
    public LocalServer? LocalServer { get; }

    /// <summary>Starts the single-player server when asked and prepares a session. Nothing connects yet.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="cancellationToken">Cancels starting a single-player server.</param>
    /// <returns>The client.</returns>
    public static DesktopClient Create(LaunchOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var connection = new ClientConnectionOptions
        {
            Host = options.Host,
            Port = options.Port,
            ZoneId = options.Zone,
            LoginPort = options.LoginPort,
            Pin = options.Pin ?? string.Empty,
            TrustMode = options.CertificateAuthority ? LoginTrustMode.Ca : null,
            PinStorePath = options.PinStore ?? LaunchOptions.DefaultPinStore,
        };
        LocalServer? local = null;
        try
        {
            if (options.SinglePlayer)
            {
                local = LocalServer.Start(options, cancellationToken);
                connection = local.Connect(connection);
            }

            var client = ClientGraph.Create(new ClientCompositionOptions { Connection = connection }, options.Game);
            return new DesktopClient(client, local);
        }
        catch
        {
            local?.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync().ConfigureAwait(false);
        if (LocalServer is not null)
        {
            await LocalServer.DisposeAsync().ConfigureAwait(false);
        }
    }
}
