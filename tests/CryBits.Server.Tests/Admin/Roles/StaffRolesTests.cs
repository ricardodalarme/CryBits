using System.Collections.Immutable;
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

/// <summary>Verifies content-defined staff roles, their rights, assignment and localized refusals.</summary>
public sealed class StaffRolesTests
{
    private static readonly ContentId<StaffRoleDefinition> HelperId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000001")
    );

    private static readonly ContentId<StaffRoleDefinition> AssignerId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000002")
    );

    private static readonly ContentId<StaffRoleDefinition> OwnerRoleId = new(
        Guid.Parse("e31002a0-0000-4000-8000-000000000003")
    );

    private static StaffRoleDefinition Helper() =>
        new()
        {
            Id = HelperId,
            Name = new LocalizationKey("role.helper.name"),
            Mark = "[Helper]",
            Color = new LookTint(102, 204, 255),
            Rights = StaffRight.Mute | StaffRight.ReadReports,
            MaxBanHours = 0,
            MaxMuteHours = 24,
            CannotTradeOrDrop = true,
            HiddenFromRankings = true,
        };

    [Fact]
    public async Task Helper_role_can_mute_and_see_reports()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Helper()));
        var admin = CreateAdmin(harness);
        Assign(harness, harness.Account.Id, HelperId.Value);
        _ = await harness.CompleteHandshakeAsync(ct);

        var muted = await admin.ExecuteAsync(AccountCommand("mute", ["Alice"], harness.Account.Id), ct);
        Assert.True(muted.IsSuccess, muted.IsFailure ? muted.Error.Message : null);
        Assert.True(harness.Moderation.IsMuted(harness.Account.Id));

        var reported = await admin.ExecuteAsync(
            new AdminCommand("report", ["Alice", "spam", "in", "chat"], "account:bob")
            {
                RequesterAccountId = Guid.Parse("b0b0b0b0-0000-4000-8000-000000000001"),
            },
            ct
        );
        Assert.True(reported.IsSuccess, reported.IsFailure ? reported.Error.Message : null);

        var reports = await admin.ExecuteAsync(AccountCommand("reports", [], harness.Account.Id), ct);
        Assert.True(reports.IsSuccess, reports.IsFailure ? reports.Error.Message : null);
        Assert.Equal("1", reports.Value.Values["count"]);
        Assert.Contains("Alice: spam in chat", reports.Value.Values["list"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("status", "read status")]
    [InlineData("sessions", "read status")]
    [InlineData("kick", "kick")]
    [InlineData("ban", "ban")]
    [InlineData("unban", "ban")]
    [InlineData("teleport", "teleport")]
    [InlineData("announce", "announce")]
    [InlineData("save-all", "save all")]
    [InlineData("reload-content", "reload content")]
    [InlineData("reset-account", "reset account")]
    [InlineData("pause", "development")]
    [InlineData("resume", "development")]
    [InlineData("step", "development")]
    [InlineData("assign-role", "assign roles")]
    [InlineData("revoke-role", "assign roles")]
    public async Task Every_command_the_helper_lacks_refuses_and_names_the_missing_right(string command, string right)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Helper()));
        var admin = CreateAdmin(harness);
        Assign(harness, harness.Account.Id, HelperId.Value);

        var result = await admin.ExecuteAsync(AccountCommand(command, ["Alice"], harness.Account.Id), ct);

        Assert.True(result.IsFailure, $"{command} must be refused for a helper.");
        Assert.Equal(AdminErrors.Unauthorized, result.Error.Code);
        Assert.Contains(command, result.Error.Message, StringComparison.Ordinal);
        Assert.Contains(right, result.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not allowed", result.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Assign_and_revoke_role_changes_what_the_account_may_do()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Helper()));
        var admin = CreateAdmin(harness);

        var assigned = await admin.ExecuteAsync(
            new AdminCommand("assign-role", [OnlineServerHarness.Username, HelperId.Value.ToString("D")]),
            ct
        );
        Assert.True(assigned.IsSuccess, assigned.IsFailure ? assigned.Error.Message : null);
        Assert.Equal(HelperId.Value.ToString("D"), assigned.Value.Values["role"]);
        var stored = Assert.Single(((FakeStaffRoleRepository)harness.StoreFactory.StaffRoles).Assignments.Values);
        Assert.Equal(harness.Account.Id, stored.AccountId);
        Assert.Equal(HelperId.Value, stored.RoleId);

        var allowed = await admin.ExecuteAsync(AccountCommand("reports", [], harness.Account.Id), ct);
        Assert.True(allowed.IsSuccess, allowed.IsFailure ? allowed.Error.Message : null);

        var refused = await admin.ExecuteAsync(AccountCommand("ban", ["Alice"], harness.Account.Id), ct);
        Assert.True(refused.IsFailure);
        Assert.Contains("ban", refused.Error.Message, StringComparison.OrdinalIgnoreCase);

        var revoked = await admin.ExecuteAsync(new AdminCommand("revoke-role", [OnlineServerHarness.Username]), ct);
        Assert.True(revoked.IsSuccess, revoked.IsFailure ? revoked.Error.Message : null);
        Assert.Empty(((FakeStaffRoleRepository)harness.StoreFactory.StaffRoles).Assignments);

        var afterRevoke = await admin.ExecuteAsync(AccountCommand("reports", [], harness.Account.Id), ct);
        Assert.True(afterRevoke.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, afterRevoke.Error.Code);
        Assert.Contains("see reports", afterRevoke.Error.Message, StringComparison.OrdinalIgnoreCase);

        var missing = await admin.ExecuteAsync(new AdminCommand("revoke-role", [OnlineServerHarness.Username]), ct);
        Assert.True(missing.IsFailure);
        Assert.Equal(AdminErrors.NotFound, missing.Error.Code);
    }

    [Fact]
    public async Task A_staff_member_cannot_grant_a_right_they_do_not_hold()
    {
        var ct = TestContext.Current.CancellationToken;
        var assigner = new StaffRoleDefinition
        {
            Id = AssignerId,
            Name = new LocalizationKey("role.assigner.name"),
            Rights = StaffRight.AssignRoles | StaffRight.Mute,
        };
        var ownerRole = new StaffRoleDefinition
        {
            Id = OwnerRoleId,
            Name = new LocalizationKey("role.owner.name"),
            Rights =
                StaffRight.ReadStatus
                | StaffRight.Kick
                | StaffRight.Ban
                | StaffRight.Mute
                | StaffRight.Teleport
                | StaffRight.Announce
                | StaffRight.SaveAll
                | StaffRight.ReloadContent
                | StaffRight.ResetAccount
                | StaffRight.Development
                | StaffRight.ReadReports
                | StaffRight.AssignRoles,
        };
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(assigner, ownerRole));
        var admin = CreateAdmin(harness);
        Assign(harness, harness.Account.Id, AssignerId.Value);

        var result = await admin.ExecuteAsync(
            AccountCommand("assign-role", ["alice", OwnerRoleId.Value.ToString("D")], harness.Account.Id),
            ct
        );

        Assert.True(result.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, result.Error.Code);
        Assert.Contains("cannot grant", result.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("read status", result.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_role_the_content_removed_refuses_with_that_reason()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Helper()));
        var admin = CreateAdmin(harness);
        Assign(harness, harness.Account.Id, Guid.Parse("e31002a0-0000-4000-8000-00000000ffff"));

        var result = await admin.ExecuteAsync(AccountCommand("status", [], harness.Account.Id), ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, result.Error.Code);
        Assert.Contains("no longer exists", result.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refusal_is_localized_in_portuguese_when_the_content_fallback_is_portuguese()
    {
        var ct = TestContext.Current.CancellationToken;
        var entries = ImmutableDictionary<LocalizationKey, string>
            .Empty.Add(
                new LocalizationKey("admin.refused.missing_right"),
                "Você não tem permissão para executar '{command}': seu cargo não tem o direito de {right}."
            )
            .Add(new LocalizationKey("admin.right.kick"), "expulsar");
        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "pt-BR",
                new LocalizationCatalog("pt-BR", entries)
            ),
            "pt-BR"
        );
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(localization, Helper()));
        var admin = CreateAdmin(harness);
        Assign(harness, harness.Account.Id, HelperId.Value);

        var result = await admin.ExecuteAsync(AccountCommand("kick", ["Alice"], harness.Account.Id), ct);

        Assert.True(result.IsFailure);
        Assert.Contains("não tem permissão", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("expulsar", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("kick", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rate_limited_report_returns_wire_error_code_nine()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Helper()));
        var admin = CreateAdmin(harness);
        harness.Admin = admin;
        _ = await harness.CompleteHandshakeAsync(ct);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Report, "Alice", "spam", Guid.Empty, 0, 0),
            ct
        );
        var first = await harness.ReadControlAsync(ct);
        Assert.Equal(MessageIds.AdminCommandResult, first.MessageId);
        Assert.Equal((ushort)0, Assert.IsType<AdminCommandResult>(first.Payload).ErrorCode);

        await harness.SendHandshakeAsync(
            harness.Channel!,
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(AdminActionKind.Report, "Alice", "again", Guid.Empty, 0, 0),
            ct
        );
        var second = await harness.ReadControlAsync(ct);
        Assert.Equal(MessageIds.AdminCommandResult, second.MessageId);
        var result = Assert.IsType<AdminCommandResult>(second.Payload);
        Assert.Equal((ushort)9, result.ErrorCode);
        Assert.Contains("too quickly", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_player_can_report_and_a_player_without_the_right_cannot_read_reports()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Helper()));
        var admin = CreateAdmin(harness);

        var reported = await admin.ExecuteAsync(
            new AdminCommand("report", ["Alice", "rude"], "account:bob")
            {
                RequesterAccountId = Guid.Parse("b0b0b0b0-0000-4000-8000-000000000001"),
            },
            ct
        );
        Assert.True(reported.IsSuccess, reported.IsFailure ? reported.Error.Message : null);

        var refused = await admin.ExecuteAsync(
            AccountCommand("reports", [], Guid.Parse("b0b0b0b0-0000-4000-8000-000000000001")),
            ct
        );
        Assert.True(refused.IsFailure);
        Assert.Equal(AdminErrors.Unauthorized, refused.Error.Code);
        Assert.Contains("see reports", refused.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Audit_records_the_content_role_identity_and_keeps_the_fixed_fallback()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(Helper()));
        var admin = CreateAdmin(harness);
        Assign(harness, harness.Account.Id, HelperId.Value);

        var reports = await admin.ExecuteAsync(AccountCommand("reports", [], harness.Account.Id), ct);
        Assert.True(reports.IsSuccess, reports.IsFailure ? reports.Error.Message : null);
        var audit = Assert.Single(((FakeAdminAuditRepository)harness.StoreFactory.AdminAudit).Records);
        Assert.Equal("reports", audit.Command);
        Assert.Equal(HelperId.Value, audit.RoleId);
        Assert.Equal("role.helper.name", audit.RoleName);
        Assert.Equal((byte)AdminRole.Player, audit.Role);

        var fixedRole = await admin.ExecuteAsync(
            new AdminCommand("status", [], "account:fixed")
            {
                RequesterAccountId = Guid.Parse("b0b0b0b0-0000-4000-8000-000000000099"),
                AccessLevel = (byte)AdminRole.Admin,
            },
            ct
        );
        Assert.True(fixedRole.IsSuccess, fixedRole.IsFailure ? fixedRole.Error.Message : null);
        var last = ((FakeAdminAuditRepository)harness.StoreFactory.AdminAudit).Records[^1];
        Assert.Equal((byte)AdminRole.Admin, last.Role);
        Assert.Equal(Guid.Empty, last.RoleId);
        Assert.Equal(string.Empty, last.RoleName);
    }

    [Fact]
    public async Task Report_and_report_list_are_localized_in_portuguese()
    {
        var ct = TestContext.Current.CancellationToken;
        var entries = ImmutableDictionary<LocalizationKey, string>
            .Empty.Add(new LocalizationKey("admin.report.sent"), "Sua denúncia foi enviada à equipe.")
            .Add(new LocalizationKey("admin.report.usage"), "Uso: report <player> <reason>.")
            .Add(new LocalizationKey("admin.report.target_limit"), "O alvo da denúncia deve ter no máximo 64 bytes.")
            .Add(new LocalizationKey("admin.report.reason_limit"), "O motivo da denúncia deve ter de 1 a 256 bytes.")
            .Add(new LocalizationKey("admin.reports.usage"), "Uso: reports [página] [tamanho da página de 1 a 50].")
            .Add(new LocalizationKey("admin.reports.empty"), "Não há denúncias da equipe.")
            .Add(
                new LocalizationKey("admin.reports.empty_page"),
                "A página {page} de {pages} não tem denúncias da equipe; {count} no total."
            )
            .Add(
                new LocalizationKey("admin.reports.summary"),
                "Página {page}/{pages} de {count} denúncia(s) da equipe. #{number} {target}: {reason}"
            );
        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "pt-BR",
                new LocalizationCatalog("pt-BR", entries)
            ),
            "pt-BR"
        );
        await using var harness = new OnlineServerHarness(contentSnapshot: ContentWithRoles(localization, Helper()));
        var admin = CreateAdmin(harness);
        Assign(harness, harness.Account.Id, HelperId.Value);
        var reporter = Guid.Parse("b0b0b0b0-0000-4000-8000-000000000001");

        var sent = await admin.ExecuteAsync(
            new AdminCommand("report", ["Alice", "rude"], "account:" + reporter.ToString("D"))
            {
                RequesterAccountId = reporter,
                AccessLevel = 0,
            },
            ct
        );
        Assert.True(sent.IsSuccess, sent.IsFailure ? sent.Error.Message : null);
        Assert.Contains("denúncia", sent.Value.Message, StringComparison.Ordinal);

        var listed = await admin.ExecuteAsync(AccountCommand("reports", [], harness.Account.Id), ct);
        Assert.True(listed.IsSuccess, listed.IsFailure ? listed.Error.Message : null);
        Assert.Contains("Página 1/1", listed.Value.Message, StringComparison.Ordinal);
        Assert.Contains("denúncia", listed.Value.Message, StringComparison.Ordinal);
        Assert.Contains("Alice: rude", listed.Value.Values["list"], StringComparison.Ordinal);
    }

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
            bans: harness.Bans ?? new BanService(harness.StoreFactory),
            moderation: harness.Moderation,
            teleports: harness.AdminTeleports,
            tickPersistence: harness.Persistence,
            content: harness.Readiness,
            timeProvider: TimeProvider.System
        );

    private static ContentSnapshot ContentWithRoles(params StaffRoleDefinition[] roles) =>
        ContentWithRoles(null, roles);

    private static ContentSnapshot ContentWithRoles(LocalizationSet? localization, params StaffRoleDefinition[] roles)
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
            localization ?? basic.Localization
        );
    }
}
