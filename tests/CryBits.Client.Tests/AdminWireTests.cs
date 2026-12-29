using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests;

/// <summary>Verifies the client administrative command wire method.</summary>
public sealed class AdminWireTests
{
    [Fact]
    public async Task Send_admin_command_sends_a_framed_control_request_after_login()
    {
        var ct = TestContext.Current.CancellationToken;
        var factory = new ScriptedConnectionFactory();
        var connection = factory.Enqueue();
        connection.Enqueue(
            MessageIds.ServerHello,
            MessageChannel.Control,
            new ServerHello(
                Guid.Parse("66666666-6666-6666-6666-666666666666"),
                30,
                30,
                ContentHash.FromUtf8("manifest"),
                0,
                (ulong)ProtocolCapabilities.Snapshots
            )
        );
        var characterId = Guid.Parse("12345678-1234-4234-8234-123456789012");
        var characters = new CharacterSummary[8];
        characters[0] = new CharacterSummary(
            characterId,
            "Hero",
            Guid.Parse("77777777-7777-4777-8777-777777777777"),
            1
        );
        for (var index = 1; index < characters.Length; index++)
        {
            characters[index] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        connection.Enqueue(
            MessageIds.AuthResult,
            MessageChannel.Control,
            new AuthResult(Guid.Parse("33333333-3333-4333-8333-333333333333"), [.. characters], 0)
        );
        connection.Enqueue(
            MessageIds.ContentManifest,
            MessageChannel.Control,
            new ContentManifest(
                ClientContentFixture.Revision.Value,
                1,
                ContentHash.FromUtf8("manifest"),
                HostTestKit.Zone
            )
        );

        var cache = new ContentCache();
        var active = new ActiveContent();
        var runtime = new ClientRuntime(new ReplicaSynchronizer(new ReplicaWorld(), ZoneId.Empty), content: () =>
            active.Snapshot ?? ClientContentFixture.Snapshot()
        );
        var session = new LiveClientSession(
            factory,
            new FixtureLoader(cache),
            runtime,
            new ClientUiLocalPlayer(),
            HostTestKit.OnlineOptions(),
            modules: HostTestKit.DefaultModules(),
            cache: cache,
            activeContent: active
        );

        Assert.True((await session.Accounts.LoginAsync("hero", "secret", ct)).Succeeded);
        var selected = await session.Characters.SelectCharacterAsync(characterId.ToString("D"), ct);
        Assert.True(selected.Succeeded, selected.Error);

        var map = Guid.Parse("44444444-4444-4444-8444-444444444444");
        var sent = await new StaffSender(session.Commands).SendAdminCommandAsync(
            AdminActionKind.Teleport,
            "Alice",
            string.Empty,
            map,
            12,
            34,
            ct
        );

        Assert.True(sent.Succeeded, sent.Error);
        var frame = Assert.Single(connection.Sends, candidate => candidate.MessageId == MessageIds.AdminCommandRequest);
        Assert.Equal(MessageChannel.Control, frame.Channel);
        Assert.True(MessageRegistry.TryRead(MessageIds.AdminCommandRequest, frame.Payload, out var decoded));
        var request = Assert.IsType<AdminCommandRequest>(decoded);
        Assert.Equal(AdminActionKind.Teleport, request.Action);
        Assert.Equal("Alice", request.Target);
        Assert.Equal(map, request.Map);
        Assert.Equal(12, request.X);
        Assert.Equal(34, request.Y);

        var reader = runtime.Events.Subscribe();
        connection.Enqueue(
            MessageIds.AdminCommandResult,
            MessageChannel.Control,
            new AdminCommandResult(2, "The requester is not allowed to run 'teleport'.")
        );
        string? observed = null;
        for (var attempt = 0; attempt < 100 && observed is null; attempt++)
        {
            await Task.Delay(10, ct);
            session.Pump();
            while (reader.TryRead(out var next))
            {
                if (next is SystemMessageRaised message)
                {
                    observed = message.Message;
                }
            }
        }

        Assert.NotNull(observed);
        Assert.Contains("not allowed", observed, StringComparison.OrdinalIgnoreCase);

        var moderation = await new StaffSender(session.Commands).SendModerationCommandAsync(
            AdminActionKind.Ban,
            "Alice",
            "cheating",
            "3d",
            ct
        );
        Assert.True(moderation.Succeeded, moderation.Error);
        var moderationFrame = connection.Sends.Last(candidate => candidate.MessageId == MessageIds.AdminCommandRequest);
        Assert.True(
            MessageRegistry.TryRead(MessageIds.AdminCommandRequest, moderationFrame.Payload, out var moderationDecoded)
        );
        var moderationRequest = Assert.IsType<AdminCommandRequest>(moderationDecoded);
        Assert.Equal(AdminActionKind.Ban, moderationRequest.Action);
        Assert.Equal("Alice", moderationRequest.Target);
        Assert.Equal("cheating", moderationRequest.Text);
        Assert.Equal(4320, moderationRequest.X);

        connection.Enqueue(
            MessageIds.AdminCommandResult,
            MessageChannel.Control,
            new AdminCommandResult(
                11,
                "This action needs a second member of staff to run the same command within 5 minutes."
            )
        );
        string? waiting = null;
        for (var attempt = 0; attempt < 100 && waiting is null; attempt++)
        {
            await Task.Delay(10, ct);
            session.Pump();
            while (reader.TryRead(out var next))
            {
                if (next is SystemMessageRaised message)
                {
                    waiting = message.Message;
                }
            }
        }

        Assert.NotNull(waiting);
        Assert.Contains("second member", waiting, StringComparison.OrdinalIgnoreCase);
        await session.DisposeAsync();
    }

    private sealed class FixtureLoader(ContentCache cache) : IContentSnapshotLoader
    {
        private readonly byte[] _bundle = "client-content-fixture"u8.ToArray();

        public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            var hash = ContentHash.From(_bundle);
            Assert.True(cache.Store(revision, hash, _bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(ClientContentFixture.Snapshot(), hash));
        }
    }
}
