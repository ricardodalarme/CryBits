using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Contracts.Components;
using CryBits.Server.Characters;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using CryBits.Networking.Handshake;
using CryBits.Networking.Errors;
using WireAdminResult = CryBits.Networking.Messages.AdminCommandResult;
using CryBits.Persistence.Models;
using CryBits.Server.Admin;
using CryBits.Server.Auth;
using CryBits.Server.Composition;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Chat;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Server.Tests.Administration;

/// <summary>Verifies administrative roles, commands, audit, moderation, teleports and content reload.</summary>
public sealed class AdminCommandsTests
{
    [Fact]
    public void Roles_map_to_permissions_and_the_host_is_an_owner()
    {
        Assert.Equal(AdminRole.Player, AdminPermissions.RoleFor((short)0));
        Assert.Equal(AdminRole.Moderator, AdminPermissions.RoleFor((short)1));
        Assert.Equal(AdminRole.Admin, AdminPermissions.RoleFor((short)2));
        Assert.Equal(AdminRole.Owner, AdminPermissions.RoleFor((short)3));

        var authorization = new RoleAdminAuthorization();
        Assert.True(
            authorization.Authorize(
                new AdminCommand("ban", ["Alice"], "account:mod") { AccessLevel = 1 }).IsFailure);
        Assert.True(
            authorization.Authorize(
                new AdminCommand("kick", ["Alice"], "account:mod") { AccessLevel = 1 }).IsSuccess);
        Assert.True(
            authorization.Authorize(
                new AdminCommand("ban", ["Alice"], "account:admin") { AccessLevel = 2 }).IsSuccess);
        Assert.True(
            authorization.Authorize(
                new AdminCommand("reload-content", [], "account:player") { AccessLevel = 0 }).IsFailure);
        Assert.True(
            authorization.Authorize(new AdminCommand("ban", ["Alice"], HostAdminAuthorization.HostRequester)).IsSuccess);
    }

    [Fact]
    public async Task Player_wire_admin_command_is_refused_and_audited_without_closing_the_session()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        var admin = CreateAdmin(harness);
        harness.Admin = admin;
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Kick, "Alice", "no", Guid.Empty, 0, 0),
            ct);

        var reply = await harness.ReadControlAsync(ct);
        Assert.Equal(MessageIds.AdminCommandResult, reply.MessageId);
        var result = Assert.IsType<WireAdminResult>(reply.Payload);
        Assert.Equal((ushort)2, result.ErrorCode);
        Assert.Contains("not allowed", result.Message, StringComparison.OrdinalIgnoreCase);
        await Task.Yield();

        Assert.Equal(SessionState.Active, actor.State);
        Assert.Equal(SessionCloseReason.None, actor.AbortReason);

        var audit = Assert.Single(Audits(harness));
        Assert.Equal("kick", audit.Command);
        Assert.Equal("Alice no", audit.Target);
        Assert.Equal("denied", audit.Outcome);
        Assert.Equal(AdminErrors.Unauthorized, audit.ErrorCode);
        Assert.NotEqual(Guid.Empty, audit.RequesterAccountId);
        Assert.True(audit.OccurredAt > DateTimeOffset.UnixEpoch);
    }

    [Fact]
    public async Task Admin_bans_from_inside_the_game_and_the_ban_blocks_a_fresh_login()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        var account = harness.Accounts.Accounts[harness.Account.Id] = harness.Account with { Access = 2 };
        var admin = CreateAdmin(harness);
        harness.Admin = admin;
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Ban, "Alice", "cheating", Guid.Empty, 0, 0),
            ct);

        var reply = await harness.ReadControlAsync(ct);
        var result = Assert.IsType<WireAdminResult>(reply.Payload);
        Assert.Equal((ushort)0, result.ErrorCode);
        await Wait.UntilAsync(
            () => actor.State == SessionState.Closed,
            "the banned session to drain and close");
        Assert.Equal(SessionCloseReason.Banned, actor.CloseReason);

        var ban = Assert.Single(((FakeBanRepository)harness.StoreFactory.Bans).Bans);
        Assert.Equal(BanKind.Account, ban.Kind);
        Assert.Equal(BanService.AccountTarget(account.Id), ban.Target);
        Assert.Equal("cheating", ban.Reason);

        // A new process boundary reads the same durable store: the account stays banned.
        var restarted = new BanService(harness.StoreFactory);
        Assert.True(await restarted.IsAccountBannedAsync(account.Id, ct));
        var authentication = new AuthenticationService(
            harness.StoreFactory,
            harness.PasswordHasher,
            bans: restarted);
        var login = await authentication.AuthenticateAsync(harness.Username, harness.Password, cancellationToken: ct);
        Assert.True(login.IsFailure);
        Assert.Equal(AuthenticationErrors.AccountBanned, login.Error.Code);

        var audit = Assert.Single(Audits(harness));
        Assert.Equal("ban", audit.Command);
        Assert.Equal("Alice cheating", audit.Target);
        Assert.Equal("succeeded", audit.Outcome);
        Assert.Equal("account:" + account.Id.ToString("D"), audit.Requester);
    }

    [Fact]
    public async Task Host_ban_then_unban_disconnects_saves_and_restores_login()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        var banned = await admin.ExecuteAsync(new AdminCommand("ban", ["Alice", "rude"]), ct);
        Assert.True(banned.IsSuccess, banned.IsFailure ? banned.Error.Message : null);
        await Wait.UntilAsync(() => actor.State == SessionState.Closed, "the banned session to close");
        Assert.Equal(SessionCloseReason.Banned, actor.CloseReason);

        var stillBanned = await harness.Authentication.AuthenticateAsync(
            harness.Username,
            harness.Password,
            cancellationToken: ct);
        Assert.True(stillBanned.IsFailure);

        var missing = await admin.ExecuteAsync(new AdminCommand("unban", ["account:00000000-0000-0000-0000-000000000000"]), ct);
        Assert.True(missing.IsFailure);
        Assert.Equal(AdminErrors.NotFound, missing.Error.Code);

        // Unban using the account identity, which the admin learns from the ban result.
        var accountId = banned.Value.Values["target"];
        var cleared = await admin.ExecuteAsync(new AdminCommand("unban", ["account:" + accountId]), ct);
        Assert.True(cleared.IsSuccess, cleared.IsFailure ? cleared.Error.Message : null);
        Assert.Empty(((FakeBanRepository)harness.StoreFactory.Bans).Bans);

        var login = await harness.Authentication.AuthenticateAsync(
            harness.Username,
            harness.Password,
            cancellationToken: ct);
        Assert.True(login.IsSuccess, login.IsFailure ? login.Error.Message : null);
    }

    [Fact]
    public async Task Kick_closes_the_target_session_and_audits_the_actor()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        var result = await admin.ExecuteAsync(new AdminCommand("kick", ["Alice", "spam"]), ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal("1", result.Value.Values["disconnected"]);
        await Wait.UntilAsync(() => actor.State == SessionState.Closed, "the kicked session to close");
        Assert.Equal(SessionCloseReason.Kicked, actor.CloseReason);
        var audit = Assert.Single(Audits(harness));
        Assert.Equal("kick", audit.Command);
        Assert.Equal("Alice spam", audit.Target);
        Assert.Equal("succeeded", audit.Outcome);
    }

    [Fact]
    public async Task Mute_blocks_chat_and_unmute_restores_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var moderation = harness.Moderation;
        var admin = CreateAdmin(harness, moderation);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        var muted = await admin.ExecuteAsync(new AdminCommand("mute", ["Alice"]), ct);
        Assert.True(muted.IsSuccess, muted.IsFailure ? muted.Error.Message : null);
        Assert.True(moderation.IsMuted(harness.Account.Id));
        Assert.True(moderation.IsSilenced(new EntityKey(actor.CharacterId)));

        (int messages, int rejections) = RunChat(harness.Content, moderation, new EntityKey(actor.CharacterId));
        Assert.Equal(0, messages);
        Assert.Equal(1, rejections);

        var unmuted = await admin.ExecuteAsync(new AdminCommand("unmute", ["Alice"]), ct);
        Assert.True(unmuted.IsSuccess, unmuted.IsFailure ? unmuted.Error.Message : null);
        Assert.False(moderation.IsMuted(harness.Account.Id));

        (messages, rejections) = RunChat(harness.Content, moderation, new EntityKey(actor.CharacterId));
        Assert.Equal(1, messages);
        Assert.Equal(0, rejections);
    }

    [Fact]
    public async Task A_mute_belongs_to_the_account_and_survives_a_restart()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var admin = CreateAdmin(harness, harness.Moderation);
        var second = TestData.Character("Alt", accountId: harness.Account.Id, characterId: Guid.CreateVersion7());
        harness.CharactersRepository.Characters[second.Id] = second;

        // By account name, with nobody online.
        var muted = await admin.ExecuteAsync(new AdminCommand("mute", [harness.Username]), ct);
        Assert.True(muted.IsSuccess, muted.IsFailure ? muted.Error.Message : null);
        Assert.True(AccountStatusPolicy.IsActive(harness.Accounts.Accounts[harness.Account.Id].Status));

        var restarted = new ModerationCache();
        var characters = new CharacterService(harness.StoreFactory, harness.PartyService, moderation: restarted);
        Assert.True((await characters.SelectAsync(harness.Account.Id, second.Id, 0, ct)).IsSuccess);
        Assert.True(restarted.IsSilenced(new EntityKey(second.Id)));
    }

    [Theory]
    [InlineData("kick", 1)]
    [InlineData("mute", 1)]
    [InlineData("ban", 2)]
    [InlineData("reset-account", 2)]
    public async Task A_command_against_a_higher_role_is_refused(string command, byte requester)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        harness.Accounts.Accounts[harness.Account.Id] = harness.Account with { Access = 3 };
        var admin = CreateAdmin(harness, harness.Moderation, recovery: new AccountRecoveryService(
            harness.StoreFactory, harness.PasswordHasher, new NoSessions()));
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);
        var target = command == "reset-account" ? harness.Username : "Alice";

        var result = await admin.ExecuteAsync(
            new AdminCommand(command, [target], "account:staff") { AccessLevel = requester, RequesterAccountId = Guid.CreateVersion7() },
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, result.Error.Code);
        Assert.Equal(SessionState.Active, actor.State);
        Assert.False(harness.Moderation.IsMuted(harness.Account.Id));
        Assert.Empty(((FakeBanRepository)harness.StoreFactory.Bans).Bans);
    }

    [Fact]
    public async Task Ban_prefers_an_online_character_name_over_an_account_name()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        var bystander = TestData.Account("bob", "unused", id: Guid.CreateVersion7());
        harness.Accounts.Accounts[bystander.Id] = bystander;
        harness.CharactersRepository.Characters[harness.Character.Id] =
            TestData.Character("Bob", harness.Account.Id, harness.Character.Id) with { Version = 0 };
        var admin = CreateAdmin(harness);
        _ = await harness.CompleteHandshakeAsync(ct);

        var banned = await admin.ExecuteAsync(new AdminCommand("ban", ["Bob"]), ct);

        Assert.True(banned.IsSuccess, banned.IsFailure ? banned.Error.Message : null);
        Assert.Equal(harness.Account.Id.ToString("D"), banned.Value.Values["target"]);
    }

    [Theory]
    [InlineData(BanKind.Account)]
    [InlineData(BanKind.Character)]
    public async Task A_ban_stored_while_the_login_is_in_flight_still_closes_the_session(BanKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        var bans = (FakeBanRepository)harness.StoreFactory.Bans;
        // The last check before publication: the second for an account, the first for a character.
        var remaining = kind == BanKind.Account ? 2 : 1;
        bans.AfterGet = looked =>
        {
            if (looked == kind && --remaining == 0)
            {
                var id = kind == BanKind.Account ? harness.Account.Id : harness.Character.Id;
                bans.Bans.Add(new BanRecord(Guid.CreateVersion7(), kind, id.ToString("D"), null, "host", DateTimeOffset.UnixEpoch));
            }
        };

        OnlineServerHarness.OnlineClient client = await harness.ConnectClientAsync(ct);
        SessionActor actor = client.Actor;
        try
        {
            _ = await harness.CompleteHandshakeOnAsync(client, ct);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
        }

        await Wait.UntilAsync(() => actor.State == SessionState.Closed, "the banned session to close");
        Assert.Equal(SessionCloseReason.Banned, actor.CloseReason);
    }

    [Fact]
    public async Task Teleport_moves_within_a_zone_at_the_next_tick_boundary()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);
        Position before = harness.Zone.World.Read<Position>(actor.SpawnHandle);

        var result = await admin.ExecuteAsync(
            new AdminCommand("teleport", ["Alice", TestData.Map.Value.ToString("D"), "10", "12"]),
            ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal(before, harness.Zone.World.Read<Position>(actor.SpawnHandle));

        _ = harness.Tick();

        Position after = harness.Zone.World.Read<Position>(actor.SpawnHandle);
        Assert.Equal(TestData.Map, after.Map);
        Assert.Equal(new TilePosition(10, 12), after.Tile);
        Assert.True(harness.Zone.World.Entities.IsAlive(actor.SpawnHandle));
        Assert.Equal(TestData.Zone, actor.Observer.Zone);
    }

    [Fact]
    public async Task Teleport_crosses_to_another_zone_through_the_transfer_path()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(
            contentSnapshot: BuildTwoZoneContent(out Guid secondMap),
            withSecondZone: true);
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        var result = await admin.ExecuteAsync(
            new AdminCommand("teleport", ["Alice", secondMap.ToString("D"), "3", "4"]),
            ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);

        _ = harness.Tick();

        Assert.Equal(harness.SecondZoneId, actor.Observer.Zone);
        Assert.False(harness.Zone.World.Entities.IsAlive(actor.SpawnHandle));
        Assert.Equal(1, harness.SecondZone!.World.Entities.AliveCount);
        EntityHandle moved = EntityHandle.None;
        foreach (var candidate in harness.SecondZone.World.Entities.Alive())
        {
            moved = candidate;
        }

        Assert.NotEqual(EntityHandle.None, moved);
        Assert.Equal(new TilePosition(3, 4), harness.SecondZone.World.Read<Position>(moved).Tile);
        Assert.Equal(1, harness.SecondZone.Spatial.Count);
    }

    [Fact]
    public async Task Announce_sends_a_system_chat_message_to_active_sessions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var admin = CreateAdmin(harness);
        _ = await harness.CompleteHandshakeAsync(ct);

        var result = await admin.ExecuteAsync(
            new AdminCommand("announce", ["Server", "restart", "soon"]),
            ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal("1", result.Value.Values["delivered"]);

        var frame = await harness.ReadControlAsync(ct);
        Assert.Equal(MessageIds.ChatMessage, frame.MessageId);
        var chat = Assert.IsType<ChatMessage>(frame.Payload);
        Assert.Equal(0u, chat.Sender);
        Assert.Equal(CryBits.Contracts.Commands.ChatChannel.System, chat.Channel);
        Assert.Equal("Server restart soon", chat.Message);
    }

    [Fact]
    public async Task Announce_resolves_a_localized_key_when_the_content_defines_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var admin = CreateAdmin(harness);
        _ = await harness.CompleteHandshakeAsync(ct);

        var result = await admin.ExecuteAsync(new AdminCommand("announce", ["@ui.server.welcome"]), ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        var frame = await harness.ReadControlAsync(ct);
        var chat = Assert.IsType<ChatMessage>(frame.Payload);
        Assert.Equal("ui.server.welcome", chat.Message);
    }

    [Fact]
    public async Task Save_all_flushes_the_active_character_snapshot_through_the_boundary()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        var result = await admin.ExecuteAsync(new AdminCommand("save-all", []), ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal("1", result.Value.Values["requested"]);
        Assert.Equal("0", result.Value.Values["rejected"]);
        Assert.Contains(harness.Worker.Enqueued, item => item.Record.Id == actor.CharacterId);
    }

    [Fact]
    public async Task Save_all_reports_a_failed_flush_without_claiming_success()
    {
        var worker = new NeverCompletingWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            new CryBits.Core.Time.TickRate(30),
            new TickPersistenceOptions { Capacity = 8, DebounceSeconds = 1 });
        var record = TestData.Character() with { Version = 0 };
        var spawn = CharacterStateMapper.ToSpawn(record, new EntityKey(record.Id), accessLevel: 0);
        Assert.True(spawn.IsSuccess);

        var result = await persistence.SaveAllAsync(
            [CharacterStateMapper.ToSnapshot(spawn.Value)],
            TimeSpan.FromMilliseconds(30),
            TestContext.Current.CancellationToken);

        Assert.False(result.Flushed);
        Assert.Equal(1, result.Pending);
        Assert.Equal(1, result.Requested);
    }

    [Fact]
    public async Task Reload_content_swaps_on_success_and_keeps_the_old_content_on_failure()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var source = new ScriptedReloadSource();
        var admin = CreateAdmin(harness, reloadSource: source);
        var original = harness.Readiness.ContentRevision;
        var next = new CryBits.Core.Ids.ContentRevision(Guid.Parse("a3000000-0000-4000-8000-000000000001"));
        source.Next = Result<ContentSnapshot>.Ok(harness.Content.WithRevision(next));

        var reloaded = await admin.ExecuteAsync(new AdminCommand("reload-content", []), ct);

        Assert.True(reloaded.IsSuccess, reloaded.IsFailure ? reloaded.Error.Message : null);
        Assert.Equal(next, harness.Readiness.ContentRevision);
        Assert.Equal(next.Value.ToString("D"), reloaded.Value.Values["revision"]);
        Assert.Equal(original.Value.ToString("D"), reloaded.Value.Values["previousRevision"]);
        Assert.Equal("True", reloaded.Value.Values["changed"]);

        _ = harness.Tick();
        Assert.Equal(next, harness.Zone.Content.Revision);

        source.Next = Result<ContentSnapshot>.Fail(AdminErrors.ReloadFailedError("broken bundle"));
        var failed = await admin.ExecuteAsync(new AdminCommand("reload-content", []), ct);

        Assert.True(failed.IsFailure);
        Assert.Equal(AdminErrors.ReloadFailed, failed.Error.Code);
        Assert.Equal(next, harness.Readiness.ContentRevision);
        Assert.Equal(2, Audits(harness).Length);
        Assert.Equal("failed", Audits(harness).Last().Outcome);
    }

    [Fact]
    public async Task Admin_audit_records_unauthorized_and_failed_commands_durably()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        var admin = CreateAdmin(harness);

        var denied = await admin.ExecuteAsync(
            new AdminCommand("ban", ["Alice"], "account:player") { AccessLevel = 0 },
            ct);
        Assert.True(denied.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, denied.Error.Code);

        var unknown = await admin.ExecuteAsync(new AdminCommand("nuke", ["Alice"]), ct);
        Assert.True(unknown.IsFailure);
        Assert.Equal(AdminErrors.UnknownCommand, unknown.Error.Code);

        var missing = await admin.ExecuteAsync(new AdminCommand("kick", ["Nobody"]), ct);
        Assert.True(missing.IsFailure);
        Assert.Equal(AdminErrors.NotFound, missing.Error.Code);

        var audits = Audits(harness);
        Assert.Equal(3, audits.Length);
        Assert.Equal(["denied", "failed", "failed"], audits.Select(entry => entry.Outcome));
        Assert.Equal(AdminErrors.Unauthorized, audits[0].ErrorCode);
        Assert.Equal(AdminErrors.UnknownCommand, audits[1].ErrorCode);
        Assert.Equal(AdminErrors.NotFound, audits[2].ErrorCode);
    }


    [Fact]
    public async Task Address_ban_blocks_login_and_character_ban_blocks_selection()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        var bans = harness.Bans!;

        Assert.True((await bans.BanAsync(BanKind.Address, "203.0.113.9", null, "host", ct)).IsSuccess);
        var auth = new AuthenticationService(harness.StoreFactory, harness.PasswordHasher, bans: bans);
        var refused = await auth.AuthenticateAsync(harness.Username, harness.Password, "203.0.113.9", ct);
        Assert.True(refused.IsFailure);
        Assert.Equal(AuthenticationErrors.AccountBanned, refused.Error.Code);
        var allowed = await auth.AuthenticateAsync(harness.Username, harness.Password, "203.0.113.10", ct);
        Assert.True(allowed.IsSuccess, allowed.IsFailure ? allowed.Error.Message : null);

        Assert.True((await bans.BanAsync(
            BanKind.Character,
            TestData.CharacterId.ToString("D"),
            null,
            "host",
            ct)).IsSuccess);
        var client = await harness.ConnectClientAsync(ct);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                NetworkContract.Hash,
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            ct);
        Assert.Equal(MessageIds.ServerHello, (await harness.ReadControlAsync(client.Channel, ct)).MessageId);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.Authenticate,
            new Authenticate(
                harness.Username,
                harness.Password,
                Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            ct);
        var authReply = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.AuthResult, authReply.MessageId);
        Assert.Equal((ushort)0, Assert.IsType<AuthResult>(authReply.Payload).ErrorCode);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.SelectCharacter,
            new SelectCharacter(TestData.CharacterId),
            ct);
        var rejection = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.ProtocolError, rejection.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.AuthFailed,
            Assert.IsType<CryBits.Networking.Messages.ProtocolError>(rejection.Payload).Code);
    }

    [Fact]
    public async Task Draining_session_disconnects_when_address_ban_is_issued()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true, remoteAddress: "203.0.113.5");
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        var result = await admin.ExecuteAsync(new AdminCommand("ban", ["address:203.0.113.5", "flood"]), ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal("Address", result.Value.Values["kind"]);
        await Wait.UntilAsync(() => actor.State == SessionState.Closed, "the address-banned session to close");
        Assert.Equal(SessionCloseReason.Banned, actor.CloseReason);
        Assert.Single(((FakeBanRepository)harness.StoreFactory.Bans).Bans,
            ban => ban.Kind == BanKind.Address && ban.Target == "203.0.113.5");
    }

    [Fact]
    public async Task Blocked_teleport_is_refused_at_queue_time()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(
            contentSnapshot: OnlineServerHarness.BuildContent([new TilePosition(10, 12)]));
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);
        Position before = harness.Zone.World.Read<Position>(actor.SpawnHandle);

        var result = await admin.ExecuteAsync(
            new AdminCommand("teleport", ["Alice", TestData.Map.Value.ToString("D"), "10", "12"]),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AdminErrors.InvalidArguments, result.Error.Code);
        Assert.Equal(0, harness.AdminTeleports.Count);
        _ = harness.Tick();
        Assert.Equal(before, harness.Zone.World.Read<Position>(actor.SpawnHandle));
    }

    [Fact]
    public async Task Same_zone_teleport_leaves_position_and_spatial_when_state_is_missing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);
        Position before = harness.Zone.World.Read<Position>(actor.SpawnHandle);
        Assert.True(harness.Zone.World.Remove<Combat>(actor.SpawnHandle));

        var result = await admin.ExecuteAsync(
            new AdminCommand("teleport", ["Alice", TestData.Map.Value.ToString("D"), "10", "12"]),
            ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);

        harness.Host.ExecuteSpawnRequests(new Tick(100));

        Assert.Equal(before, harness.Zone.World.Read<Position>(actor.SpawnHandle));
        Assert.Equal(1, harness.Zone.Spatial.Count);
    }

    [Fact]
    public async Task Announce_skips_sessions_that_are_not_active()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var admin = CreateAdmin(harness);
        SessionActor active = await harness.CompleteHandshakeAsync(ct);
        OnlineServerHarness.OnlineClient connecting = await harness.ConnectClientAsync(ct);

        var result = await admin.ExecuteAsync(new AdminCommand("announce", ["Server", "soon"]), ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal("1", result.Value.Values["delivered"]);
        Assert.Equal(SessionState.Active, active.State);
        Assert.DoesNotContain(MessageIds.ChatMessage, harness.SentControlMessageIds(connecting.Channel));
        var frame = await harness.ReadControlAsync(ct);
        Assert.Equal(MessageIds.ChatMessage, frame.MessageId);
    }

    [Fact]
    public async Task Address_ban_normalization_covers_ipv6_ranges_and_mapped_ipv4()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(withBans: true);
        var bans = harness.Bans!;

        var ipv6 = await bans.BanAsync(BanKind.Address, "2001:db8:1:2:aaaa::1", "range", "host", ct);
        Assert.True(ipv6.IsSuccess, ipv6.IsFailure ? ipv6.Error.Message : null);
        Assert.Equal("2001:db8:1:2::/64", ipv6.Value.Target);
        Assert.True(await bans.IsAddressBannedAsync("2001:db8:1:2:bbbb::2", ct));
        Assert.False(await bans.IsAddressBannedAsync("2001:db8:1:3::1", ct));

        var mapped = await bans.BanAsync(BanKind.Address, "::ffff:203.0.113.9", null, "host", ct);
        Assert.True(mapped.IsSuccess, mapped.IsFailure ? mapped.Error.Message : null);
        Assert.Equal("203.0.113.9", mapped.Value.Target);
        Assert.True(await bans.IsAddressBannedAsync("203.0.113.9", ct));

        var auth = new AuthenticationService(harness.StoreFactory, harness.PasswordHasher, bans: bans);
        var refusedMapped = await auth.AuthenticateAsync(harness.Username, harness.Password, "203.0.113.9", ct);
        Assert.True(refusedMapped.IsFailure);
        Assert.Equal(AuthenticationErrors.AccountBanned, refusedMapped.Error.Code);
        var refusedV6 = await auth.AuthenticateAsync(harness.Username, harness.Password, "2001:db8:1:2:cccc::3", ct);
        Assert.True(refusedV6.IsFailure);
        Assert.Equal(AuthenticationErrors.AccountBanned, refusedV6.Error.Code);
    }

    [Fact]
    public async Task Ipv6_address_ban_disconnects_an_active_session_in_the_range()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(
            withBans: true,
            remoteAddress: "2001:db8:1:2:bbbb::2");
        var admin = CreateAdmin(harness);
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);

        var result = await admin.ExecuteAsync(
            new AdminCommand("ban", ["address:2001:db8:1:2:aaaa::1", "flood"]),
            ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal("2001:db8:1:2::/64", result.Value.Values["target"]);
        await Wait.UntilAsync(() => actor.State == SessionState.Closed, "the banned IPv6 session to close");
        Assert.Equal(SessionCloseReason.Banned, actor.CloseReason);
    }

    [Fact]
    public async Task Denied_and_unknown_audit_spam_is_coalesced_and_bounded()
    {
        var ct = TestContext.Current.CancellationToken;
        var audits = new FakeAdminAuditRepository();
        var store = new FakePersistenceStoreFactory(
            new FakeAccountRepository(),
            new FakeCharacterRepository(),
            new FakePartyRepository(),
            adminAudit: audits);
        var admin = new AdminService(new FakeSessionManager(), new RecordingWorldRuntime(), store: store);
        var requesterAccount = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

        for (var index = 0; index < 40; index++)
        {
            var denied = await admin.ExecuteAsync(
                new AdminCommand("kick", [$"target-{index}"], "account:player")
                {
                    AccessLevel = 0,
                    RequesterAccountId = requesterAccount,
                },
                ct);
            Assert.True(denied.IsFailure);
            Assert.Equal(AdminErrors.Unauthorized, denied.Error.Code);

            var unknown = await admin.ExecuteAsync(
                new AdminCommand($"unknown-{index}", ["Alice"], "account:player"),
                ct);
            Assert.True(unknown.IsFailure);
            Assert.Equal(AdminErrors.UnknownCommand, unknown.Error.Code);
        }

        Assert.Equal(2, audits.Records.Count);
        Assert.Contains(audits.Records, record => record.Command == "kick" && record.Outcome == "denied");
        Assert.Contains(audits.Records, record => record.Command == "unknown-0" && record.ErrorCode == AdminErrors.UnknownCommand);
    }

    [Fact]
    public async Task Audit_records_every_argument_not_only_the_first()
    {
        var ct = TestContext.Current.CancellationToken;
        var audits = new FakeAdminAuditRepository();
        var store = new FakePersistenceStoreFactory(
            new FakeAccountRepository(),
            new FakeCharacterRepository(),
            new FakePartyRepository(),
            adminAudit: audits);
        var admin = new AdminService(new FakeSessionManager(), new RecordingWorldRuntime(), store: store);

        var result = await admin.ExecuteAsync(new AdminCommand("kick", ["Alice", "spam", "reason"]), ct);

        Assert.True(result.IsFailure);
        var audit = Assert.Single(audits.Records);
        Assert.Equal("kick", audit.Command);
        Assert.Equal("Alice spam reason", audit.Target);
    }

    [Fact]
    public async Task Audit_persistence_failure_is_reported_instead_of_success()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new FakePersistenceStoreFactory(
            new FakeAccountRepository(),
            new FakeCharacterRepository(),
            new FakePartyRepository(),
            adminAudit: new FailingAdminAuditRepository());
        var admin = new AdminService(new FakeSessionManager(), new RecordingWorldRuntime(), store: store);

        var result = await admin.ExecuteAsync(new AdminCommand("status", []), ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AdminErrors.PersistenceFailed, result.Error.Code);
    }

    private sealed class FailingAdminAuditRepository : CryBits.Persistence.Repositories.IAdminAuditRepository
    {
        public Task<Result> RecordAsync(
            AdminAuditRecord record,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Fail(CryBits.Persistence.PersistenceErrors.InvalidStateError("audit store down")));

        public Task<Result<ImmutableArray<AdminAuditRecord>>> ListRecentAsync(
            int limit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<ImmutableArray<AdminAuditRecord>>.Fail(
                CryBits.Persistence.PersistenceErrors.InvalidStateError("audit store down")));
    }

    private sealed class NoSessions : IAccountSessionTerminator
    {
        public int EndSessions(Guid accountId, long credentialVersion) => 0;
    }

    private static AdminService CreateAdmin(
        OnlineServerHarness harness,
        ModerationCache? moderation = null,
        IContentReloadSource? reloadSource = null,
        AccountRecoveryService? recovery = null) =>
        new(
            harness.Manager,
            harness.World,
            recovery: recovery,
            authorization: new RoleAdminAuthorization(),
            store: harness.StoreFactory,
            bans: harness.Bans ?? new BanService(harness.StoreFactory),
            moderation: moderation,
            teleports: harness.AdminTeleports,
            tickPersistence: harness.Persistence,
            content: harness.Readiness,
            contentState: harness.Readiness,
            reloadSource: reloadSource,
            timeProvider: TimeProvider.System);

    private static AdminAuditRecord[] Audits(OnlineServerHarness harness) =>
        [.. ((FakeAdminAuditRepository)harness.StoreFactory.AdminAudit).Records];

    private static (int Messages, int Rejections) RunChat(
        ContentSnapshot content,
        ModerationCache moderation,
        EntityKey key)
    {
        using var services = new ServiceCollection()
            .AddSingleton(moderation)
            .BuildServiceProvider();
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new NullSnapshotSink(),
            services: services);
        ZoneState zone = layout.Zones[0].Factory!(content);
        ChatSystem chat = Assert.IsType<ChatSystem>(
            layout.Zones[0].ScheduledSystems.Single(system => system.SystemType == typeof(ChatSystem)).Instance);
        EntityHandle player = ReplicationTestKit.NewPlayer(zone, 10, 10, "Alice", key);
        var boundary = new BuffersPhaseBoundary(zone.World);
        boundary.Commands.Add(
            new CryBits.Contracts.Commands.ChatCommand(
                player,
                1,
                CryBits.Contracts.Commands.ChatChannel.Global,
                CryBits.Core.Collections.FixedString256.From("hello"),
                default));
        zone.BeginTick(new CryBits.Core.Time.Tick(1), content);
        var context = new SystemContext(
            zone.World,
            content,
            new TickContext(
                new CryBits.Core.Time.Tick(1),
                new CryBits.Core.Time.TickRate(30),
                content.Revision,
                zone.WorldSeed),
            zone.Spatial,
            zone.Journal,
            zone.Random,
            boundary.Commands,
            boundary.Events,
            boundary.Structural);
        chat.Execute(in context);
        boundary.Events.EndPhase();
        zone.EndTick();
        return (
            boundary.Events.Read<CryBits.Contracts.Events.ChatMessageEvent>().Length,
            boundary.Events.Read<CryBits.Contracts.Events.CommandRejectedEvent>().Length);
    }

    private static ContentSnapshot BuildTwoZoneContent(out Guid secondMapId)
    {
        ContentSnapshot basic = OnlineServerHarness.BuildContent();
        MapContent source = basic.Maps.Get(TestData.Map);
        var secondMap = Guid.Parse("a4000000-0000-4000-8000-000000000001");
        secondMapId = secondMap;
        MapDefinition secondDefinition = source.Definition with
        {
            Id = new MapId(secondMap),
            Zone = new ZoneId(Guid.Parse("12121212-1212-1212-1212-121212121212")),
            Warps = [],
        };

        return new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            basic.Definitions,
            new MapCatalog(
            [
                new MapContent(source.Definition, source.Chunks),
                new MapContent(secondDefinition, source.Chunks),
            ]),
            basic.Assets,
            basic.Rules,
            basic.Localization);
    }

    private sealed class NullSnapshotSink : ICharacterSnapshotSink
    {
        public bool TryEnqueue(in CryBits.Simulation.Snapshots.CharacterSnapshot snapshot) => true;
    }

    private sealed class ScriptedReloadSource : IContentReloadSource
    {
        public Result<ContentSnapshot> Next { get; set; } =
            Result<ContentSnapshot>.Fail(AdminErrors.ReloadFailedError("not configured"));

        public Task<Result<ContentSnapshot>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Next);
    }

    private sealed class NeverCompletingWorker : ICharacterPersistenceWorker
    {
        public int SavedCount => 0;

        public int FailedCount => 0;

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TryEnqueue(CharacterRecord record, bool disconnectPriority) => true;

        public bool HasPending(Guid characterId) => true;

        public bool CanEnqueueTrades(int count) => true;

        public bool TryEnqueueJointSave(
            CharacterRecord first,
            CharacterRecord second,
            string changeType,
            string changeJson,
            Guid changeId,
        System.Collections.Immutable.ImmutableArray<CryBits.Persistence.Models.ItemHistoryRecord> history = default) => false;

        public bool IsJointSavePending(Guid changeId) => false;

        public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }
}
