using CryBits.Server.Admin;
using CryBits.Server.App;

namespace CryBits.Server.Tests.Administration;

/// <summary>Verifies the host console parses and runs operator commands.</summary>
public sealed class AdminConsoleTests
{
    [Fact]
    public void Parser_splits_quoted_arguments_and_reports_unclosed_quotes()
    {
        Assert.True(
            AdminConsoleParser.TryParse("announce \"Server restart in 5 minutes\"", out var command, out var error));
        Assert.Null(error);
        Assert.Equal("announce", command.Name);
        Assert.Equal(HostAdminAuthorization.HostRequester, command.RequestedBy);
        Assert.Equal("Server restart in 5 minutes", Assert.Single(command.Arguments));

        Assert.False(AdminConsoleParser.TryParse("announce \"unclosed", out _, out var malformed));
        Assert.Contains("not closed", malformed, StringComparison.OrdinalIgnoreCase);
        Assert.False(AdminConsoleParser.TryParse("  ", out _, out _));
    }

    [Fact]
    public async Task Console_executes_host_commands_and_prints_results()
    {
        var admin = new AdminService(new FakeSessionManager(), new RecordingWorldRuntime());
        var input = new StringReader("status\nkick Nobody\n");
        var output = new StringWriter();
        var console = new ServerConsole(admin, input, output);

        await console.StartAsync(TestContext.Current.CancellationToken);
        await console.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await console.StopAsync(TestContext.Current.CancellationToken);

        var text = output.ToString();
        Assert.Contains("Server status.", text, StringComparison.Ordinal);
        Assert.Contains("admin.not_found", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Console_command_is_audited_as_a_host_action()
    {
        var store = (FakePersistenceStoreFactory)new FakePersistenceStoreFactory(
            new FakeAccountRepository(),
            new FakeCharacterRepository(),
            new FakePartyRepository());
        var admin = new AdminService(
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            store: store);
        var output = new StringWriter();
        var console = new ServerConsole(admin, new StringReader("status\n"), output);

        await console.StartAsync(TestContext.Current.CancellationToken);
        await console.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await console.StopAsync(TestContext.Current.CancellationToken);

        var audit = Assert.Single(((FakeAdminAuditRepository)store.AdminAudit).Records);
        Assert.Equal("status", audit.Command);
        Assert.Equal("host", audit.Requester);
        Assert.Equal("succeeded", audit.Outcome);
    }
}
