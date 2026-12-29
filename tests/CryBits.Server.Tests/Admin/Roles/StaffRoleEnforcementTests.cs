using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Networking.Messages;
using CryBits.Persistence.Records;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Moderation;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Tests.Sessions;
using CryBits.Server.Zones;
using Microsoft.Extensions.Time.Testing;

namespace CryBits.Server.Tests.Admin.Roles;

/// <summary>Verifies staff role limits, map scope, approval, extra login and character rules.</summary>
public sealed class StaffRoleEnforcementTests
{
    private static readonly ContentId<StaffRoleDefinition> WardenId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000010")
    );

    private static readonly ContentId<StaffRoleDefinition> RestrictedId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000011")
    );

    private static readonly ContentId<StaffRoleDefinition> SecondStaffId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000012")
    );

    private static readonly ContentId<StaffRoleDefinition> StewardId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000013")
    );

    private static readonly ContentId<StaffRoleDefinition> FieldStaffId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000014")
    );

    private static readonly ContentId<StaffRoleDefinition> AddressBanId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000015")
    );

    private static readonly MapId OtherMapId = new(Guid.Parse("e31002a0-0000-4000-8000-0000000000f1"));

    [Fact]
    public async Task Timed_ban_uses_the_role_limit_and_stores_its_expiry()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Warden()), withBans: true);
        var admin = CreateAdmin(harness, clock);
        Assign(harness, harness.Account.Id, WardenId.Value);

        var banned = await admin.ExecuteAsync(
            AccountCommand("ban", [OnlineServerHarness.Username, "3d", "cheating"], harness.Account.Id),
            ct
        );

        Assert.True(banned.IsSuccess, banned.IsFailure ? banned.Error.Message : null);
        var ban = Assert.Single(((FakeBanRepository)harness.StoreFactory.Bans).Bans);
        Assert.Equal("cheating", ban.Reason);
        Assert.Equal(clock.GetUtcNow().AddDays(3), ban.ExpiresAt);
        Assert.Equal(
            ban.ExpiresAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            banned.Value.Values["expiresAt"]
        );
    }

    [Fact]
    public async Task Ban_longer_than_the_role_limit_is_refused_with_the_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Warden()), withBans: true);
        var admin = CreateAdmin(harness, clock);
        Assign(harness, harness.Account.Id, WardenId.Value);

        var refused = await admin.ExecuteAsync(
            AccountCommand("ban", [OnlineServerHarness.Username, "4d"], harness.Account.Id),
            ct
        );

        Assert.True(refused.IsFailure);
        Assert.Equal(AdminErrors.LimitExceeded, refused.Error.Code);
        Assert.Contains("72", refused.Error.Message, StringComparison.Ordinal);
        Assert.Empty(((FakeBanRepository)harness.StoreFactory.Bans).Bans);
    }

    [Fact]
    public async Task Timed_mute_uses_the_role_limit_and_expires()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        var moderation = new ModerationCache(clock);
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Warden()));
        var admin = CreateAdmin(harness, clock, moderation);
        Assign(harness, harness.Account.Id, WardenId.Value);

        var muted = await admin.ExecuteAsync(
            AccountCommand("mute", [OnlineServerHarness.Username, "2h"], harness.Account.Id),
            ct
        );

        Assert.True(muted.IsSuccess, muted.IsFailure ? muted.Error.Message : null);
        var stored = harness.Accounts.Accounts[harness.Account.Id];
        Assert.True((stored.Status & AccountStatusPolicy.Muted) != 0);
        Assert.Equal(clock.GetUtcNow().AddHours(2), stored.MuteExpiresAt);
        Assert.True(moderation.IsMuted(harness.Account.Id));

        // Wall-clock time alone does not end a timed mute: the tick snapshot does.
        clock.Advance(TimeSpan.FromHours(3));
        Assert.True(moderation.IsMuted(harness.Account.Id));
        moderation.Advance(new Core.Time.Tick((3 * 60 * 60 * 30) + 1));
        Assert.False(moderation.IsMuted(harness.Account.Id));

        var restarted = new ModerationCache(clock);
        var characters = new CharacterService(harness.StoreFactory, timeProvider: clock, moderation: restarted);
        Assert.True((await characters.SelectAsync(harness.Account.Id, harness.Character.Id, 0, ct)).IsSuccess);
        Assert.False(restarted.IsSilenced(new EntityKey(harness.Character.Id)));
    }

    [Fact]
    public async Task Mute_longer_than_the_role_limit_is_refused_with_the_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Warden()));
        var admin = CreateAdmin(harness, clock, new ModerationCache(clock));
        Assign(harness, harness.Account.Id, WardenId.Value);

        var refused = await admin.ExecuteAsync(
            AccountCommand("mute", [OnlineServerHarness.Username, "25h"], harness.Account.Id),
            ct
        );

        Assert.True(refused.IsFailure);
        Assert.Equal(AdminErrors.LimitExceeded, refused.Error.Code);
        Assert.Contains("24", refused.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Map_scope_refuses_a_target_on_another_map()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Restricted()));
        var admin = CreateAdmin(harness, clock, new ModerationCache(clock));
        Assign(harness, harness.Account.Id, RestrictedId.Value);

        var refused = await admin.ExecuteAsync(
            AccountCommand("mute", [OnlineServerHarness.Username], harness.Account.Id),
            ct
        );

        Assert.True(refused.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, refused.Error.Code);
        Assert.Contains("certain maps", refused.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Two_different_staff_members_are_needed_for_a_strong_action()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        await using var harness = new OnlineServerHarness(
            contentSnapshot: ContentWithRoles(SecondStaff()),
            withBans: true
        );
        var admin = CreateAdmin(harness, clock);
        var second = TestData.Account("bob", "hash", "argon2id");
        var target = TestData.Account("target", "hash", "argon2id");
        harness.Accounts.Accounts[second.Id] = second;
        harness.Accounts.Accounts[target.Id] = target;
        Assign(harness, harness.Account.Id, SecondStaffId.Value);
        Assign(harness, second.Id, SecondStaffId.Value);

        var waiting = await admin.ExecuteAsync(AccountCommand("ban", ["target", "1h", "rude"], harness.Account.Id), ct);
        Assert.True(waiting.IsFailure);
        Assert.Equal(AdminErrors.ApprovalPending, waiting.Error.Code);
        Assert.Contains("second member", waiting.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(((FakeBanRepository)harness.StoreFactory.Bans).Bans);

        var repeated = await admin.ExecuteAsync(
            AccountCommand("ban", ["target", "1h", "rude"], harness.Account.Id),
            ct
        );
        Assert.True(repeated.IsFailure);
        Assert.Equal(AdminErrors.ApprovalPending, repeated.Error.Code);
        Assert.Empty(((FakeBanRepository)harness.StoreFactory.Bans).Bans);

        var approved = await admin.ExecuteAsync(AccountCommand("ban", ["target", "1h", "rude"], second.Id), ct);
        Assert.True(approved.IsSuccess, approved.IsFailure ? approved.Error.Message : null);
        Assert.DoesNotContain("approval", approved.Value.Values.Keys);
        var ban = Assert.Single(((FakeBanRepository)harness.StoreFactory.Bans).Bans);
        Assert.Equal("rude", ban.Reason);
        Assert.Equal(clock.GetUtcNow().AddHours(1), ban.ExpiresAt);
    }

    [Fact]
    public async Task Extra_login_step_challenges_before_the_content_manifest()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Steward()));
        Assign(harness, harness.Account.Id, StewardId.Value);
        var client = await harness.ConnectClientAsync(ct);

        await harness.SendHandshakeAsync(client.Channel, MessageIds.ClientHello, harness.Hello(), ct);
        Assert.Equal(MessageIds.ServerHello, (await harness.ReadControlAsync(client.Channel, ct)).MessageId);
        Assert.Equal(MessageIds.AuthResult, (await harness.ReadControlAsync(client.Channel, ct)).MessageId);

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.SelectCharacter,
            new SelectCharacter(harness.Character.Id),
            ct
        );
        var challenge = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.StaffLoginChallenge, challenge.MessageId);
        Assert.NotEmpty(Assert.IsType<StaffLoginChallenge>(challenge.Payload).RoleName);
        Assert.DoesNotContain(MessageIds.ContentManifest, OnlineServerHarness.SentControlMessageIds(client.Channel));

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.StaffLoginConfirm,
            new StaffLoginConfirm(harness.Character.Id),
            ct
        );
        var manifest = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.ContentManifest, manifest.MessageId);
        var contentManifest = Assert.IsType<ContentManifest>(manifest.Payload);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ZoneReady,
            new ZoneReady(TestData.Zone.Value, contentManifest.ContentRevision),
            ct
        );
        await Wait.UntilAsync(
            () => client.Actor.State is SessionState.EnteringZone or SessionState.Active or SessionState.Closed,
            "the session to await the tick-boundary spawn"
        );
        harness.Tick();
        await Wait.UntilAsync(() => client.Actor.State == SessionState.Active, "the staff session to become active");
    }

    [Fact]
    public void Spawned_staff_character_has_the_role_mark_colour_and_flags()
    {
        var content = ContentWithRoles(FieldStaff());
        var zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var record = TestData.Character("Alice", characterId: Guid.Parse("e31002a0-0000-4000-8000-0000000000a1"));
        var spawn = new CharacterSpawnRequest(record, new EntityKey(record.Id), 0, FieldStaffId.Value);

        var spawned = new CharacterSpawner().Spawn(zone, content, spawn);

        Assert.True(spawned.IsSuccess, spawned.IsFailure ? spawned.Error.Message : null);
        var profile = zone.World.Read<PlayerProfile>(spawned.Value);
        Assert.Equal("[GM]", profile.Mark.ToString());
        Assert.Equal(0xFF102030u, profile.Color);
        Assert.True(StaffCharacterFlags.HasCannotTradeOrDrop(profile.StaffFlags));
        Assert.True(StaffCharacterFlags.HasHiddenFromRankings(profile.StaffFlags));
    }

    [Fact]
    public async Task Map_scope_uses_the_tick_boundary_map_snapshot_not_the_live_world()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Restricted()));
        var admin = CreateAdmin(harness, clock, new ModerationCache(clock));
        Assign(harness, harness.Account.Id, RestrictedId.Value);
        var actor = await harness.CompleteHandshakeAsync(ct);
        harness.Tick();
        Assert.Equal(TestData.Map, actor.CurrentMap);

        // Changing the tick-thread world off the tick must not move the administrator's map lookup.
        using (var position = harness.Zone.World.Write<Contracts.Movement.Position>(actor.SpawnHandle))
        {
            position.Value = position.Value with { Map = OtherMapId };
        }

        var refused = await admin.ExecuteAsync(
            AccountCommand("mute", [OnlineServerHarness.Username], harness.Account.Id),
            ct
        );

        Assert.True(refused.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, refused.Error.Code);
        Assert.Contains("certain maps", refused.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Address_ban_map_scope_checks_impacted_online_players()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        const string Address = "203.0.113.7";
        await using var harness = new OnlineServerHarness(
            contentSnapshot: ContentWithRoles(AddressBan()),
            withBans: true,
            remoteAddress: Address
        );
        var admin = CreateAdmin(harness, clock, new ModerationCache(clock));
        Assign(harness, harness.Account.Id, AddressBanId.Value);
        _ = await harness.CompleteHandshakeAsync(ct);
        harness.Tick();

        var refused = await admin.ExecuteAsync(
            AccountCommand("ban", ["address:" + Address, "1h", "flood"], harness.Account.Id),
            ct
        );

        Assert.True(refused.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, refused.Error.Code);
        Assert.Contains("certain maps", refused.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(((FakeBanRepository)harness.StoreFactory.Bans).Bans);
    }

    [Fact]
    public async Task Assigning_and_revoking_a_role_refreshes_the_online_character_profile()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(FieldStaff()));
        var admin = CreateAdmin(harness);
        var actor = await harness.CompleteHandshakeAsync(ct);
        harness.Tick();
        var before = harness.Zone.World.Read<PlayerProfile>(actor.SpawnHandle);
        Assert.True(before.Mark.IsEmpty);
        Assert.Equal(0u, before.Color);
        Assert.Equal(StaffCharacterFlags.None, before.StaffFlags);

        var assigned = await admin.ExecuteAsync(
            new AdminCommand("assign-role", [OnlineServerHarness.Username, FieldStaffId.Value.ToString("D")]),
            ct
        );
        Assert.True(assigned.IsSuccess, assigned.IsFailure ? assigned.Error.Message : null);
        Assert.Equal(1, harness.StaffProfiles.Count);
        harness.Tick();

        var afterAssign = harness.Zone.World.Read<PlayerProfile>(actor.SpawnHandle);
        Assert.Equal("[GM]", afterAssign.Mark.ToString());
        Assert.Equal(0xFF102030u, afterAssign.Color);
        Assert.True(StaffCharacterFlags.HasCannotTradeOrDrop(afterAssign.StaffFlags));
        Assert.True(StaffCharacterFlags.HasHiddenFromRankings(afterAssign.StaffFlags));

        var revoked = await admin.ExecuteAsync(new AdminCommand("revoke-role", [OnlineServerHarness.Username]), ct);
        Assert.True(revoked.IsSuccess, revoked.IsFailure ? revoked.Error.Message : null);
        harness.Tick();

        var afterRevoke = harness.Zone.World.Read<PlayerProfile>(actor.SpawnHandle);
        Assert.True(afterRevoke.Mark.IsEmpty);
        Assert.Equal(0u, afterRevoke.Color);
        Assert.Equal(StaffCharacterFlags.None, afterRevoke.StaffFlags);
    }

    [Fact]
    public async Task Wire_mute_and_ban_carry_duration_and_reason_and_keep_the_old_forms()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Warden()), withBans: true);
        var admin = CreateAdmin(harness, clock, new ModerationCache(clock));
        Assign(harness, harness.Account.Id, WardenId.Value);
        var bob = TestData.Account("bob", "hash", "argon2id");
        harness.Accounts.Accounts[bob.Id] = bob;
        harness.Admin = admin;
        var actor = await harness.CompleteHandshakeAsync(ct);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Mute, "Alice", "spam in chat", Guid.Empty, 120, 0),
            ct
        );
        var muted = Assert.IsType<AdminCommandResult>((await harness.ReadControlAsync(ct)).Payload);
        Assert.Equal((ushort)0, muted.ErrorCode);
        Assert.Contains("spam in chat", muted.Message, StringComparison.OrdinalIgnoreCase);
        var stored = harness.Accounts.Accounts[harness.Account.Id];
        Assert.Equal(clock.GetUtcNow().AddHours(2), stored.MuteExpiresAt);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Ban, "bob", "cheating", Guid.Empty, 4320, 0),
            ct
        );
        var banned = Assert.IsType<AdminCommandResult>((await harness.ReadControlAsync(ct)).Payload);
        Assert.Equal((ushort)0, banned.ErrorCode);
        var ban = Assert.Single(((FakeBanRepository)harness.StoreFactory.Bans).Bans);
        Assert.Equal("cheating", ban.Reason);
        Assert.Equal(clock.GetUtcNow().AddDays(3), ban.ExpiresAt);

        // The old wire form carries no duration field; its text is still the reason.
        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Mute, "Alice", string.Empty, Guid.Empty, 0, 0),
            ct
        );
        Assert.Equal(
            (ushort)0,
            Assert.IsType<AdminCommandResult>((await harness.ReadControlAsync(ct)).Payload).ErrorCode
        );
    }

    [Fact]
    public async Task Approval_waiting_returns_wire_code_eleven()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        await using var harness = new OnlineServerHarness(
            contentSnapshot: ContentWithRoles(SecondStaff()),
            withBans: true
        );
        var admin = CreateAdmin(harness, clock);
        var target = TestData.Account("target", "hash", "argon2id");
        harness.Accounts.Accounts[target.Id] = target;
        Assign(harness, harness.Account.Id, SecondStaffId.Value);
        harness.Admin = admin;
        _ = await harness.CompleteHandshakeAsync(ct);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Ban, "target", "rude", Guid.Empty, 60, 0),
            ct
        );

        var result = Assert.IsType<AdminCommandResult>((await harness.ReadControlAsync(ct)).Payload);
        Assert.Equal((ushort)11, result.ErrorCode);
        Assert.Contains("second member", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(((FakeBanRepository)harness.StoreFactory.Bans).Bans);
    }

    private static AdminCommand AccountCommand(string name, string[] arguments, Guid accountId) =>
        new(name, arguments, "account:" + accountId.ToString("D")) { RequesterAccountId = accountId, AccessLevel = 0 };

    private static void Assign(OnlineServerHarness harness, Guid accountId, Guid roleId) =>
        ((FakeStaffRoleRepository)harness.StoreFactory.StaffRoles).Assignments[accountId] =
            new StaffRoleAssignmentRecord(accountId, roleId, "host", DateTimeOffset.UnixEpoch);

    private static AdminService CreateAdmin(
        OnlineServerHarness harness,
        TimeProvider? timeProvider = null,
        ModerationCache? moderation = null
    ) =>
        TestAdmin.Create(
            harness.Manager,
            harness.World,
            authorization: new RoleAdminAuthorization(harness.Readiness),
            store: harness.StoreFactory,
            bans: new BanService(harness.StoreFactory, timeProvider),
            moderation: moderation ?? harness.Moderation,
            teleports: harness.AdminTeleports,
            tickPersistence: harness.Persistence,
            content: harness.Readiness,
            timeProvider: timeProvider ?? TimeProvider.System,
            staffProfiles: harness.StaffProfiles
        );

    private static StaffRoleDefinition Warden() =>
        new()
        {
            Id = WardenId,
            Name = new LocalizationKey("role.warden.name"),
            Rights = StaffRight.Ban | StaffRight.Mute | StaffRight.Kick | StaffRight.Teleport | StaffRight.ReadReports,
            MaxBanHours = 72,
            MaxMuteHours = 24,
            AllowedMaps = [TestData.Map],
            Mark = "[Warden]",
        };

    private static StaffRoleDefinition Restricted() =>
        new()
        {
            Id = RestrictedId,
            Name = new LocalizationKey("role.restricted.name"),
            Rights = StaffRight.Mute,
            MaxMuteHours = 24,
            AllowedMaps = [OtherMapId],
        };

    private static StaffRoleDefinition SecondStaff() =>
        new()
        {
            Id = SecondStaffId,
            Name = new LocalizationKey("role.second.name"),
            Rights = StaffRight.Ban,
            MaxBanHours = 24,
            NeedsSecondStaff = true,
        };

    private static StaffRoleDefinition Steward() =>
        new()
        {
            Id = StewardId,
            Name = new LocalizationKey("role.steward.name"),
            Rights = StaffRight.ReadStatus,
            ExtraLoginStep = true,
        };

    private static StaffRoleDefinition FieldStaff() =>
        new()
        {
            Id = FieldStaffId,
            Name = new LocalizationKey("role.field.name"),
            Rights = StaffRight.ReadStatus,
            Mark = "[GM]",
            Color = new LookTint(0x10, 0x20, 0x30),
            CannotTradeOrDrop = true,
            HiddenFromRankings = true,
        };

    private static StaffRoleDefinition AddressBan() =>
        new()
        {
            Id = AddressBanId,
            Name = new LocalizationKey("role.address_ban.name"),
            Rights = StaffRight.Ban,
            MaxBanHours = 24,
            AllowedMaps = [OtherMapId],
        };

    private static ContentSnapshot ContentWithRoles(params StaffRoleDefinition[] roles)
    {
        var basic = OnlineServerHarness.BuildContent();
        var definitions = basic.Definitions with { StaffRoles = new DefinitionCatalog<StaffRoleDefinition>(roles) };
        return new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            definitions,
            basic.Maps,
            basic.Assets,
            basic.Rules,
            basic.Localization
        );
    }
}
