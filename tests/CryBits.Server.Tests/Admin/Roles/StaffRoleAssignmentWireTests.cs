using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Persistence.Records;
using CryBits.Server.Admin;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Moderation;
using CryBits.Server.Tests.Integration;

namespace CryBits.Server.Tests.Admin.Roles;

/// <summary>Verifies wire mapping of role and report actions and role escalation guards.</summary>
public sealed class StaffRoleAssignmentWireTests
{
    private static readonly ContentId<StaffRoleDefinition> HelperId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000021")
    );

    private static readonly ContentId<StaffRoleDefinition> ManagerId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000022")
    );

    private static readonly ContentId<StaffRoleDefinition> StrongId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000023")
    );

    private static readonly ContentId<StaffRoleDefinition> LongMuteId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000024")
    );

    private static readonly ContentId<StaffRoleDefinition> EverywhereId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000025")
    );

    private static readonly ContentId<StaffRoleDefinition> FreeTradeId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000026")
    );

    [Fact]
    public async Task Wire_actions_nine_to_twelve_map_arguments_and_return_a_report_page()
    {
        var ct = TestContext.Current.CancellationToken;
        var content = ContentWithRoles(Helper());
        await using var harness = new OnlineServerHarness(contentSnapshot: content);
        harness.Accounts.Accounts[harness.Account.Id] = harness.Account with { Access = 3 };
        var bob = TestData.Account("bob", "hash", "argon2id");
        harness.Accounts.Accounts[bob.Id] = bob;
        var admin = CreateAdmin(harness);
        harness.Admin = admin;
        _ = await harness.CompleteHandshakeAsync(ct);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.AssignRole, "bob", HelperId.Value.ToString("D"), Guid.Empty, 0, 0),
            ct
        );
        var assigned = await harness.ReadControlAsync(ct);
        Assert.Equal(MessageIds.AdminCommandResult, assigned.MessageId);
        Assert.Equal((ushort)0, Assert.IsType<AdminCommandResult>(assigned.Payload).ErrorCode);
        var repository = (FakeStaffRoleRepository)harness.StoreFactory.StaffRoles;
        Assert.Equal(HelperId.Value, repository.Assignments[bob.Id].RoleId);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.RevokeRole, "bob", string.Empty, Guid.Empty, 0, 0),
            ct
        );
        var revoked = await harness.ReadControlAsync(ct);
        Assert.Equal((ushort)0, Assert.IsType<AdminCommandResult>(revoked.Payload).ErrorCode);
        Assert.Empty(repository.Assignments);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Report, "Alice", "spam", Guid.Empty, 0, 0),
            ct
        );
        var reported = await harness.ReadControlAsync(ct);
        Assert.Equal((ushort)0, Assert.IsType<AdminCommandResult>(reported.Payload).ErrorCode);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Reports, string.Empty, string.Empty, Guid.Empty, 1, 10),
            ct
        );
        var summary = await harness.ReadControlAsync(ct);
        Assert.Equal((ushort)0, Assert.IsType<AdminCommandResult>(summary.Payload).ErrorCode);
        var pageFrame = await harness.ReadControlAsync(ct);
        Assert.Equal(MessageIds.AdminReportsPage, pageFrame.MessageId);
        var page = Assert.IsType<AdminReportsPage>(pageFrame.Payload);
        Assert.Equal(1, page.Page);
        Assert.Equal(10, page.PageSize);
        Assert.Equal(1, page.Total);
        var entry = Assert.Single(page.Reports);
        Assert.Equal("Alice", entry.Target);
        Assert.Equal("spam", entry.Reason);
    }

    [Fact]
    public async Task Accented_report_fields_are_bounded_by_bytes_and_a_full_page_is_sent()
    {
        var ct = TestContext.Current.CancellationToken;
        var content = ContentWithRoles(Helper());
        await using var harness = new OnlineServerHarness(contentSnapshot: content);
        harness.Accounts.Accounts[harness.Account.Id] = harness.Account with { Access = 3 };
        var admin = CreateAdmin(harness);
        harness.Admin = admin;
        _ = await harness.CompleteHandshakeAsync(ct);

        string tooLongTarget = new('é', 40);
        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Report, tooLongTarget, "spam", Guid.Empty, 0, 0),
            ct
        );
        var refused = Assert.IsType<AdminCommandResult>((await harness.ReadControlAsync(ct)).Payload);
        Assert.NotEqual((ushort)0, refused.ErrorCode);
        Assert.Contains("64 bytes", refused.Message, StringComparison.Ordinal);

        string accentedTarget = new('é', 32);
        string accentedReason = new('é', 40);
        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Report, accentedTarget, accentedReason, Guid.Empty, 0, 0),
            ct
        );
        Assert.Equal(
            (ushort)0,
            Assert.IsType<AdminCommandResult>((await harness.ReadControlAsync(ct)).Payload).ErrorCode
        );

        for (var index = 0; index < 49; index++)
        {
            var reporter = Guid.Parse($"b0b0b0b0-0000-4000-8000-{index + 1:x12}");
            var seeded = await admin.ExecuteAsync(
                new AdminCommand("report", ["target-" + index, "spam"], "account:" + reporter.ToString("D"))
                {
                    RequesterAccountId = reporter,
                    AccessLevel = 0,
                },
                ct
            );
            Assert.True(seeded.IsSuccess, seeded.IsFailure ? seeded.Error.Message : null);
        }

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Reports, string.Empty, string.Empty, Guid.Empty, 1, 50),
            ct
        );
        var summary = Assert.IsType<AdminCommandResult>((await harness.ReadControlAsync(ct)).Payload);
        Assert.Equal((ushort)0, summary.ErrorCode);
        var pageFrame = await harness.ReadControlAsync(ct);
        Assert.Equal(MessageIds.AdminReportsPage, pageFrame.MessageId);
        var page = Assert.IsType<AdminReportsPage>(pageFrame.Payload);
        Assert.Equal(50, page.Total);
        Assert.Equal(50, page.Reports.Length);
        Assert.Contains(page.Reports, entry => entry.Target == accentedTarget && entry.Reason == accentedReason);
    }

    [Fact]
    public async Task Assigning_or_revoking_an_equal_or_higher_role_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        var content = ContentWithRoles(Helper(), Manager(), Strong());
        await using var harness = new OnlineServerHarness(contentSnapshot: content);
        var bob = TestData.Account("bob", "hash", "argon2id");
        var charlie = TestData.Account("charlie", "hash", "argon2id");
        harness.Accounts.Accounts[bob.Id] = bob;
        harness.Accounts.Accounts[charlie.Id] = charlie;
        Assign(harness, harness.Account.Id, ManagerId.Value);
        Assign(harness, bob.Id, ManagerId.Value);
        Assign(harness, charlie.Id, StrongId.Value);
        var admin = CreateAdmin(harness);

        var equal = await admin.ExecuteAsync(
            AccountCommand("assign-role", ["bob", HelperId.Value.ToString("D")], harness.Account.Id),
            ct
        );
        Assert.True(equal.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, equal.Error.Code);
        Assert.Contains("equal or higher role", equal.Error.Message, StringComparison.OrdinalIgnoreCase);

        var revokeEqual = await admin.ExecuteAsync(AccountCommand("revoke-role", ["bob"], harness.Account.Id), ct);
        Assert.True(revokeEqual.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, revokeEqual.Error.Code);

        var revokeHigher = await admin.ExecuteAsync(AccountCommand("revoke-role", ["charlie"], harness.Account.Id), ct);
        Assert.True(revokeHigher.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, revokeHigher.Error.Code);
    }

    [Fact]
    public async Task Self_escalation_and_stronger_limits_maps_or_rules_are_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        var content = ContentWithRoles(Helper(), Manager(), Strong(), LongMute(), Everywhere(), FreeTrade());
        await using var harness = new OnlineServerHarness(contentSnapshot: content);
        var bob = TestData.Account("bob", "hash", "argon2id");
        harness.Accounts.Accounts[bob.Id] = bob;
        Assign(harness, harness.Account.Id, ManagerId.Value);
        var admin = CreateAdmin(harness);

        var rights = await admin.ExecuteAsync(
            AccountCommand(
                "assign-role",
                [OnlineServerHarness.Username, StrongId.Value.ToString("D")],
                harness.Account.Id
            ),
            ct
        );
        Assert.True(rights.IsFailure);
        Assert.Contains("cannot grant", rights.Error.Message, StringComparison.OrdinalIgnoreCase);

        foreach (var role in new[] { LongMuteId, EverywhereId, FreeTradeId })
        {
            var refused = await admin.ExecuteAsync(
                AccountCommand("assign-role", ["bob", role.Value.ToString("D")], harness.Account.Id),
                ct
            );
            Assert.True(refused.IsFailure, $"{role.Value} must be refused as escalation.");
            Assert.Equal(AdminErrors.Unauthorized, refused.Error.Code);
            Assert.Contains("stronger limits", refused.Error.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static StaffRoleDefinition Helper() =>
        new()
        {
            Id = HelperId,
            Name = new LocalizationKey("role.helper.name"),
            Rights = StaffRight.Mute | StaffRight.ReadReports,
            MaxMuteHours = 24,
        };

    private static StaffRoleDefinition Manager() =>
        new()
        {
            Id = ManagerId,
            Name = new LocalizationKey("role.manager.name"),
            Rights = StaffRight.AssignRoles | StaffRight.Mute,
            MaxMuteHours = 24,
            AllowedMaps = [TestData.Map],
            CannotTradeOrDrop = true,
        };

    private static StaffRoleDefinition Strong() =>
        new()
        {
            Id = StrongId,
            Name = new LocalizationKey("role.strong.name"),
            Rights = StaffRight.AssignRoles | StaffRight.Mute | StaffRight.Ban,
            MaxMuteHours = 24,
            AllowedMaps = [TestData.Map],
            CannotTradeOrDrop = true,
        };

    private static StaffRoleDefinition LongMute() =>
        new()
        {
            Id = LongMuteId,
            Name = new LocalizationKey("role.long_mute.name"),
            Rights = StaffRight.Mute,
            MaxMuteHours = 48,
        };

    private static StaffRoleDefinition Everywhere() =>
        new()
        {
            Id = EverywhereId,
            Name = new LocalizationKey("role.everywhere.name"),
            Rights = StaffRight.Mute,
            MaxMuteHours = 24,
            AllowedMaps = [],
        };

    private static StaffRoleDefinition FreeTrade() =>
        new()
        {
            Id = FreeTradeId,
            Name = new LocalizationKey("role.free_trade.name"),
            Rights = StaffRight.Mute,
            MaxMuteHours = 24,
            AllowedMaps = [TestData.Map],
            CannotTradeOrDrop = false,
        };

    private static AdminCommand AccountCommand(string name, string[] arguments, Guid accountId) =>
        new(name, arguments, "account:" + accountId.ToString("D")) { RequesterAccountId = accountId, AccessLevel = 0 };

    private static void Assign(OnlineServerHarness harness, Guid accountId, Guid roleId) =>
        ((FakeStaffRoleRepository)harness.StoreFactory.StaffRoles).Assignments[accountId] =
            new StaffRoleAssignmentRecord(accountId, roleId, "host", DateTimeOffset.UnixEpoch);

    private static AdminService CreateAdmin(OnlineServerHarness harness) =>
        TestAdmin.Create(
            harness.Manager,
            harness.World,
            authorization: new RoleAdminAuthorization(harness.Readiness),
            store: harness.StoreFactory,
            bans: new BanService(harness.StoreFactory),
            moderation: harness.Moderation,
            teleports: harness.AdminTeleports,
            tickPersistence: harness.Persistence,
            content: harness.Readiness,
            timeProvider: TimeProvider.System
        );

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
