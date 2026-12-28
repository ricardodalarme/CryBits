using CryBits.Client;
using CryBits.Client.Content;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests;

/// <summary>Verifies the client extra login confirmation for staff characters.</summary>
public sealed class StaffLoginWireTests
{
    [Fact]
    public async Task Staff_character_waits_for_confirmation_before_the_content_manifest()
    {
        var ct = TestContext.Current.CancellationToken;
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(
            MessageIds.ServerHello,
            MessageChannel.Control,
            new ServerHello(
                Guid.Parse("66666666-6666-6666-6666-666666666666"),
                30,
                30,
                ContentHash.FromUtf8("manifest"),
                0,
                (ulong)ProtocolCapabilities.Snapshots));
        var characterId = Guid.Parse("12345678-1234-4234-8234-123456789012");
        var characters = new CryBits.Networking.Messages.CharacterSummary[8];
        characters[0] = new CryBits.Networking.Messages.CharacterSummary(
            characterId,
            "Hero",
            Guid.Parse("77777777-7777-4777-8777-777777777777"),
            1);
        for (var index = 1; index < characters.Length; index++)
        {
            characters[index] = new CryBits.Networking.Messages.CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        connection.Enqueue(
            MessageIds.AuthResult,
            MessageChannel.Control,
            new AuthResult(Guid.Parse("33333333-3333-4333-8333-333333333333"), [.. characters], 0));
        connection.Enqueue(
            MessageIds.StaffLoginChallenge,
            MessageChannel.Control,
            new StaffLoginChallenge("Helper"));
        connection.Enqueue(
            MessageIds.ContentManifest,
            MessageChannel.Control,
            new ContentManifest(
                ClientContentFixture.Revision.Value,
                1,
                ContentHash.FromUtf8("manifest"),
                HostTestKit.Zone));

        var cache = new ContentCache();
        var active = new ActiveContent();
        var runtime = new ClientRuntime(
            new ReplicaSynchronizer(new ReplicaWorld(), ZoneId.Empty),
            content: () => active.Snapshot ?? ClientContentFixture.Snapshot());
        var session = new LiveClientSession(
            factory,
            new FixtureLoader(cache),
            runtime,
            new ClientUiLocalPlayer(),
            HostTestKit.OnlineOptions(),
            cache: cache,
            activeContent: active);

        Assert.True((await session.Accounts.LoginAsync("hero", "secret", ct)).Succeeded);
        ClientCommandResult select = await session.Characters.SelectCharacterAsync(characterId.ToString("D"), ct);
        Assert.False(select.Succeeded);
        Assert.NotNull(session.Characters.PendingStaffLogin);
        Assert.Equal("Helper", session.Characters.PendingStaffLogin!.RoleName);
        Assert.DoesNotContain(connection.Sends, static frame => frame.MessageId == MessageIds.StaffLoginConfirm);

        ClientCommandResult confirmed = await session.Characters.ConfirmStaffLoginAsync(ct);
        Assert.True(confirmed.Succeeded, confirmed.Error);
        Assert.Null(session.Characters.PendingStaffLogin);
        Assert.Contains(connection.Sends, static frame => frame.MessageId == MessageIds.StaffLoginConfirm);
        Assert.Contains(connection.Sends, static frame => frame.MessageId == MessageIds.ZoneReady);
        await session.DisposeAsync();
    }

    private sealed class FixtureLoader(ContentCache cache) : IContentSnapshotLoader
    {
        private readonly byte[] _bundle = "client-content-fixture"u8.ToArray();

        public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            ContentHash hash = ContentHash.From(_bundle);
            Assert.True(cache.Store(revision, hash, _bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(ClientContentFixture.Snapshot(), hash));
        }
    }
}
