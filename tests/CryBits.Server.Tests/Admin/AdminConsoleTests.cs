using System.Diagnostics.CodeAnalysis;
using CryBits.Server.Admin;
using CryBits.Server.App;

namespace CryBits.Server.Tests.Admin;

/// <summary>Verifies the host console parses and runs operator commands.</summary>
public sealed class AdminConsoleTests
{
    [Fact]
    public void Parser_splits_quoted_arguments_and_reports_unclosed_quotes()
    {
        Assert.True(
            AdminConsoleParser.TryParse("announce \"Server restart in 5 minutes\"", out var command, out var error)
        );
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
        var admin = TestAdmin.Create(new FakeSessionManager(), new RecordingWorldRuntime());
        var input = new StringReader("status\nkick Nobody\n");
        var output = new StringWriter();
        var console = new ServerConsole(admin, input: input, output: output);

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
        var store = new FakePersistenceStoreFactory(new FakeAccountRepository(), new FakeCharacterRepository());
        var admin = TestAdmin.Create(new FakeSessionManager(), new RecordingWorldRuntime(), store: store);
        var output = new StringWriter();
        var console = new ServerConsole(admin, input: new StringReader("status\n"), output: output);

        await console.StartAsync(TestContext.Current.CancellationToken);
        await console.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await console.StopAsync(TestContext.Current.CancellationToken);

        var audit = Assert.Single(((FakeAdminAuditRepository)store.AdminAudit).Records);
        Assert.Equal("status", audit.Command);
        Assert.Equal("host", audit.Requester);
        Assert.Equal("succeeded", audit.Outcome);
    }

    [Fact]
    public async Task Stopping_does_not_wait_for_a_read_that_blocks_the_thread()
    {
        var ct = TestContext.Current.CancellationToken;
        var admin = TestAdmin.Create(new FakeSessionManager(), new RecordingWorldRuntime());
        using var input = new BlockingReader();
        var console = new ServerConsole(admin, input: input, output: new StringWriter());

        // Like the process console, this reader blocks the calling thread inside ReadLineAsync.
        await Task.Run(() => console.StartAsync(ct), ct).WaitAsync(TimeSpan.FromSeconds(1), ct);
        await console.StopAsync(ct).WaitAsync(TimeSpan.FromSeconds(1), ct);
        await console.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(1), ct);
    }

    private sealed class BlockingReader : TextReader
    {
        [SuppressMessage(
            "Usage",
            "CA2213:Disposable fields should be disposed",
            Justification = "An abandoned read still waits on it; the event is left to the collector."
        )]
        private readonly ManualResetEventSlim _closed = new();

        public override string? ReadLine()
        {
            _closed.Wait();
            return null;
        }

        public override Task<string?> ReadLineAsync() => Task.FromResult(ReadLine());

        protected override void Dispose(bool disposing)
        {
            // Releases the abandoned read; the event is left to the collector because that read still holds it.
            _closed.Set();
            base.Dispose(disposing);
        }
    }
}
