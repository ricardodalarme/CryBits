using CryBits.Client.Composition;
using CryBits.Client.Composition.Assets;
using CryBits.Client.Composition.Audio;
using CryBits.Client.Composition.Connection;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.Composition.Shell;
using CryBits.Client.Composition.Ticker;
using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Content;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.Views.Controls;
using CryBits.Net.Abstractions;
using CryBits.Net.Loopback;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Client.Host.Tests;

/// <summary>Verifies the composition roots resolve without touching a device or a socket.</summary>
public sealed class ClientCompositionTests
{
    [Fact]
    public async Task Online_composition_resolves_every_service_without_connecting()
    {
        ClientCompositionOptions options = HostTestKit.OnlineOptions();
        IConfiguration configuration = HostTestKit.Configuration(options);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsClient(configuration);

        await using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.NotNull(provider.GetRequiredService<ClientRuntime>());
        Assert.NotNull(provider.GetRequiredService<LiveClientSession>());
        Assert.NotNull(provider.GetRequiredService<IClientSessionCommands>());
        Assert.NotNull(provider.GetRequiredService<ContentCache>());
        Assert.NotNull(provider.GetRequiredService<ContentFileStore>());
        Assert.NotNull(provider.GetRequiredService<ContentRevisionService>());
        Assert.NotNull(provider.GetRequiredService<ActiveContent>());
        Assert.NotNull(provider.GetRequiredService<AudioHost>());
        Assert.NotNull(provider.GetRequiredService<IGameViewportHost>());
        Assert.NotNull(provider.GetRequiredService<IGameFrameTicker>());
        Assert.NotNull(provider.GetRequiredService<IAssetImageSource>());
        Assert.NotNull(provider.GetRequiredService<IFontAtlas>());
        Assert.NotNull(provider.GetRequiredService<IClientShell>());
        Assert.NotNull(provider.GetRequiredService<IItemLabelResolver>());
        Assert.NotNull(provider.GetRequiredService<IClientConnectionFactory>());
        Assert.IsType<QuicClientConnectionFactory>(provider.GetRequiredService<IClientConnectionFactory>());

        // Resolving the session proves the graph is lazy: no handshake ran and the state machine is still
        // disconnected.
        Assert.Equal(CryBits.Client.Runtime.Connection.ClientSessionState.Disconnected, provider
            .GetRequiredService<LiveClientSession>()
            .Session
            .State);
    }

    [Fact]
    public async Task Offline_composition_resolves_every_service_with_a_loopback_factory()
    {
        string cache = Path.Combine(Path.GetTempPath(), "crybits-offline-composition", Guid.NewGuid().ToString("N"));
        ClientCompositionOptions options = HostTestKit.OfflineOptions(cache);
        IConfiguration configuration = HostTestKit.Configuration(options);
        var network = new LoopbackNetwork(LoopbackNetworkOptions.Default);
        var address = new TransportAddress("127.0.0.1", 0);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCryBitsClient(configuration);
        services.AddCryBitsOfflineTransport(network, address);

        await using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.NotNull(provider.GetRequiredService<LiveClientSession>());
        Assert.IsType<LoopbackClientConnectionFactory>(provider.GetRequiredService<IClientConnectionFactory>());
        Assert.IsType<LocalContentSnapshotLoader>(provider.GetRequiredService<IContentSnapshotLoader>());
    }

    [Fact]
    public void Online_validation_names_the_missing_content_service()
    {
        ClientCompositionOptions options = HostTestKit.OnlineOptions() with
        {
            Content = new ClientContentOptions
            {
                Address = "",
                Token = "",
                CacheDirectory = Path.GetTempPath(),
            },
        };

        var result = new ClientCompositionOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, failure => failure.Contains("Address", StringComparison.Ordinal));
        Assert.Contains(result.Failures!, failure => failure.Contains("Token", StringComparison.Ordinal));
    }

    [Fact]
    public void Online_validation_names_the_missing_certificate_trust_decision()
    {
        ClientCompositionOptions options = HostTestKit.OnlineOptions() with
        {
            Connection = new ClientConnectionOptions
            {
                Host = "127.0.0.1",
                Port = 7777,
                ServerCertificateFingerprint = null,
            },
        };

        var result = new ClientCompositionOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(
            result.Failures!,
            failure => failure.Contains("certificate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Online_validation_requires_a_zone_id_until_the_protocol_derives_it()
    {
        ClientCompositionOptions options = HostTestKit.OnlineOptions() with
        {
            Connection = new ClientConnectionOptions
            {
                Host = "127.0.0.1",
                Port = 7777,
                ServerCertificateFingerprint = new string('a', 64),
                ZoneId = Guid.Empty,
            },
        };

        var result = new ClientCompositionOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, failure => failure.Contains("ZoneId", StringComparison.Ordinal));
    }

    [Fact]
    public void Offline_validation_ignores_network_requirements()
    {
        string cache = Path.Combine(Path.GetTempPath(), "crybits-offline-validation", Guid.NewGuid().ToString("N"));
        var result = new ClientCompositionOptionsValidator().Validate(
            null,
            HostTestKit.OfflineOptions(cache));

        Assert.False(result.Failed);
    }
}
