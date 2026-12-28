using CryBits.Server.Admin;
using CryBits.Server.Tests.Integration;
using Microsoft.Extensions.Time.Testing;

namespace CryBits.Server.Tests.Admin;

/// <summary>Verifies report rate limits, eviction, expiry and audit quietness.</summary>
public sealed class ReportCommandsTests
{
    [Fact]
    public async Task One_reporter_is_rate_limited_and_no_report_is_audited()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        AdminService admin = CreateAdmin(clock, out FakeAdminAuditRepository audit, out FakeStaffRoleRepository staffRoles);
        var reporter = Guid.Parse("b0b0b0b0-0000-4000-8000-000000000001");

        var first = await admin.ExecuteAsync(Report(reporter, "Alice", "spam"), ct);
        Assert.True(first.IsSuccess, first.IsFailure ? first.Error.Message : null);
        Assert.Equal(0, staffRoles.GetCount);

        var tooSoon = await admin.ExecuteAsync(Report(reporter, "Alice", "again"), ct);
        Assert.True(tooSoon.IsFailure);
        Assert.Equal(AdminErrors.RateLimited, tooSoon.Error.Code);
        Assert.Contains("too quickly", tooSoon.Error.Message, StringComparison.OrdinalIgnoreCase);

        for (var index = 0; index < 4; index++)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            var sent = await admin.ExecuteAsync(Report(reporter, "Alice", "spam " + index), ct);
            Assert.True(sent.IsSuccess, sent.IsFailure ? sent.Error.Message : null);
        }

        clock.Advance(TimeSpan.FromSeconds(30));
        var capped = await admin.ExecuteAsync(Report(reporter, "Alice", "over cap"), ct);
        Assert.True(capped.IsFailure);
        Assert.Equal(AdminErrors.RateLimited, capped.Error.Code);
        Assert.Contains("too many", capped.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(audit.Records);

        var listed = await admin.ExecuteAsync(new AdminCommand("reports", []), ct);
        Assert.True(listed.IsSuccess, listed.IsFailure ? listed.Error.Message : null);
        Assert.Equal("5", listed.Value.Values["count"]);
    }

    [Fact]
    public async Task Reports_expire_and_the_reporter_can_send_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        AdminService admin = CreateAdmin(clock, out _, out _);
        var reporter = Guid.Parse("b0b0b0b0-0000-4000-8000-000000000002");

        Assert.True((await admin.ExecuteAsync(Report(reporter, "Alice", "old"), ct)).IsSuccess);
        clock.Advance(TimeSpan.FromHours(25));

        var listed = await admin.ExecuteAsync(new AdminCommand("reports", []), ct);
        Assert.True(listed.IsSuccess);
        Assert.Equal("0", listed.Value.Values["count"]);
        Assert.True((await admin.ExecuteAsync(Report(reporter, "Alice", "new"), ct)).IsSuccess);
    }

    [Fact]
    public async Task A_full_board_evicts_the_oldest_report_instead_of_refusing_everyone()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        AdminService admin = CreateAdmin(clock, out FakeAdminAuditRepository audit, out _);

        const int capacity = 200;
        for (var index = 0; index <= capacity; index++)
        {
            var reporter = Guid.Parse($"b0b0b0b0-0000-4000-8000-{index + 1:x12}");
            var sent = await admin.ExecuteAsync(Report(reporter, "target-" + index, "spam"), ct);
            Assert.True(sent.IsSuccess, sent.IsFailure ? sent.Error.Message : null);
        }

        var listed = await admin.ExecuteAsync(new AdminCommand("reports", []), ct);
        Assert.True(listed.IsSuccess);
        Assert.Equal(capacity.ToString(System.Globalization.CultureInfo.InvariantCulture), listed.Value.Values["count"]);
        Assert.Contains("target-200", listed.Value.Values["list"], StringComparison.Ordinal);
        Assert.DoesNotContain("target-0:", listed.Value.Values["list"], StringComparison.Ordinal);
        Assert.DoesNotContain(audit.Records, static record => record.Command == "report");
    }

    private static AdminCommand Report(Guid accountId, string target, string reason) =>
        new("report", [target, reason], "account:" + accountId.ToString("D"))
        {
            RequesterAccountId = accountId,
            AccessLevel = 0,
        };

    private static AdminService CreateAdmin(
        FakeTimeProvider clock,
        out FakeAdminAuditRepository audit,
        out FakeStaffRoleRepository staffRoles)
    {
        audit = new FakeAdminAuditRepository();
        staffRoles = new FakeStaffRoleRepository();
        var store = new FakePersistenceStoreFactory(
            new FakeAccountRepository(),
            new FakeCharacterRepository(),
            adminAudit: audit,
            staffRoles: staffRoles);
        return new AdminService(
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            store: store,
            timeProvider: clock);
    }
}
