using CryBits.Client.Composition;
using CryBits.Client.Composition.Audio;
using CryBits.Client.Composition.Connection;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.Composition.Ticker;
using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Content;
using CryBits.Client.Runtime.Replication;
using CryBits.Client.UI.Adapters;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Client.Host.Tests;

/// <summary>
/// The shared fakes and builders for the client host tests.
/// </summary>
internal static class HostTestKit
{
    internal static readonly Guid Zone = Guid.Parse("11111111-1111-1111-1111-111111111111");

    internal static ClientCompositionOptions OnlineOptions() => new()
    {
        Offline = false,
        Connection = new ClientConnectionOptions
        {
            Host = "127.0.0.1",
            Port = 7777,
            ZoneId = Zone,
            ServerCertificateFingerprint = new string('a', 64),
        },
        Content = new ClientContentOptions
        {
            Address = "https://content.example:5180",
            Token = "test-token",
            CacheDirectory = Path.Combine(Path.GetTempPath(), "crybits-client-host-tests", Guid.NewGuid().ToString("N")),
        },
        Host = new ClientHostOptions { Headless = true },
        Audio = new ClientAudioOptions { Enabled = false },
    };

    internal static ClientCompositionOptions OfflineOptions(string cacheDirectory) => new()
    {
        Offline = true,
        Content = new ClientContentOptions
        {
            CacheDirectory = cacheDirectory,
            Revision = OfflineDefaults.ContentRevision.Value.ToString("D"),
        },
        Host = new ClientHostOptions { Headless = true },
        Audio = new ClientAudioOptions { Enabled = false },
    };

    internal static IConfiguration Configuration(ClientCompositionOptions options)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Client:Offline"] = options.Offline ? "true" : "false",
            ["Client:Connection:Host"] = options.Connection.Host,
            ["Client:Connection:Port"] = options.Connection.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Client:Connection:ZoneId"] = options.Connection.ZoneId.ToString("D"),
            ["Client:Connection:ServerCertificateFingerprint"] = options.Connection.ServerCertificateFingerprint,
            ["Client:Content:Address"] = options.Content.Address,
            ["Client:Content:Token"] = options.Content.Token,
            ["Client:Content:CacheDirectory"] = options.Content.CacheDirectory,
            ["Client:Content:Revision"] = options.Content.Revision,
            ["Client:Host:Headless"] = "true",
            ["Client:Audio:Enabled"] = "false",
        };

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    internal static LiveClientSession Session(ClientCompositionOptions options)
    {
        var runtime = new ClientRuntime(new ReplicaSynchronizer(new ReplicaWorld(), ZoneId.Empty));
        return new LiveClientSession(
            new ThrowingConnectionFactory(),
            new EmptyContentLoader(),
            runtime,
            new ClientUiLocalPlayer(),
            options);
    }

    internal static LiveClientSession Session(
        ClientCompositionOptions options,
        IClientConnectionFactory factory,
        IContentSnapshotLoader? loader = null,
        ContentCache? cache = null,
        CryBits.Client.Composition.Assets.ActiveContent? activeContent = null)
    {
        var runtime = new ClientRuntime(new ReplicaSynchronizer(new ReplicaWorld(), ZoneId.Empty));
        return new LiveClientSession(
            factory,
            loader ?? new EmptyContentLoader(),
            runtime,
            new ClientUiLocalPlayer(),
            options,
            cache: cache,
            activeContent: activeContent);
    }

    internal static AudioHost SilentAudio(ClientCompositionOptions options) =>
        new(null, InlineClientThreadDispatcher.Instance, options.Audio);

    internal sealed class ThrowingConnectionFactory : IClientConnectionFactory
    {
        public ValueTask<IClientConnection> ConnectAsync(CancellationToken ct) =>
            throw new InvalidOperationException("This test must not open a transport.");
    }

    internal sealed class EmptyContentLoader : IContentSnapshotLoader
    {
        public Task<ContentSnapshotLoadResult> LoadAsync(
            ContentRevision revision,
            CancellationToken ct = default) =>
            Task.FromResult(
                ContentSnapshotLoadResult.Ok(
                    new ContentSnapshot(
                        revision.IsEmpty ? OfflineDefaults.ContentRevision : revision,
                        ContentSchemaVersion.Current,
                        DefinitionSet.Empty,
                        CryBits.Content.Maps.MapCatalog.Empty,
                        CryBits.Content.Assets.AssetCatalog.Empty,
                        CryBits.Content.Rules.GameRules.Default,
                        CryBits.Content.Localization.LocalizationSet.Empty),
                    CryBits.Core.Hashing.ContentHash.FromUtf8("test-content")));
    }

    internal sealed class RecordingUiDispatcher : IUiThreadDispatcher
    {
        public bool IsCurrentThread { get; set; } = true;

        public List<Action> Posted { get; } = [];

        public void Post(Action action) => Posted.Add(action);

        public Task InvokeAsync(Action action)
        {
            if (!IsCurrentThread)
            {
                return Task.FromException(new InvalidOperationException("Off the UI thread."));
            }

            action();
            return Task.CompletedTask;
        }
    }

    internal sealed class NullFrameTicker : CryBits.Client.UI.Ports.IGameFrameTicker
    {
        public bool IsRunning { get; private set; }

        public void Start(Action onFrame) => IsRunning = true;

        public void Stop() => IsRunning = false;
    }
}
