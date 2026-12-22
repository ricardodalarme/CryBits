using CryBits.Client.Composition;
using CryBits.Client.Composition.Connection;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Content;
using CryBits.Client.Runtime.Replication;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;

namespace CryBits.Client.Host.Tests;

/// <summary>
/// The shared fakes and builders for the client host tests.
/// </summary>
internal static class HostTestKit
{
    internal static readonly Guid Zone = Guid.Parse("11111111-1111-1111-1111-111111111111");

    internal static ClientCompositionOptions OnlineOptions() => new()
    {
        Connection = new ClientConnectionOptions { ZoneId = Zone },
    };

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
        ActiveContent? activeContent = null)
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
                        revision.IsEmpty ? new ContentRevision(Zone) : revision,
                        ContentSchemaVersion.Current,
                        DefinitionSet.Empty,
                        CryBits.Content.Maps.MapCatalog.Empty,
                        CryBits.Content.Assets.AssetCatalog.Empty,
                        CryBits.Content.Rules.GameRules.Default,
                        CryBits.Content.Localization.LocalizationSet.Empty),
                    CryBits.Core.Hashing.ContentHash.FromUtf8("test-content")));
    }
}
