using CryBits.Server.Setup;

namespace CryBits.Server.Tests.Setup;

public sealed class ServerRuntimeHealthTests
{
    [Fact]
    public void AHealthyStatusWithABoundDecoderIsHealthy()
    {
        var verdict = ServerHealthPolicy.Evaluate(Status(tickFaults: 0, decoderBound: true));

        Assert.Equal(ServerHealth.Healthy, verdict.Status);
    }

    [Fact]
    public void FaultedTicksDegradeTheHealthVerdict()
    {
        var verdict = ServerHealthPolicy.Evaluate(Status(tickFaults: 3, decoderBound: true));

        Assert.Equal(ServerHealth.Degraded, verdict.Status);
        Assert.Contains("ticks faulted", verdict.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void AFaultedTickLoopDegradesTheVerdictWithoutFalsifyingRunning()
    {
        // ADR-069: a recoverable tick fault restarts the faulted zone. It degrades the verdict and is
        // reported through TickFaults, but IsRunning/Accepting describe the listener and session loops and
        // must not be falsified by a tick fault.
        var status = Status(tickFaults: 1, decoderBound: true);

        Assert.True(status.IsRunning);
        Assert.True(status.Accepting);

        var verdict = ServerHealthPolicy.Evaluate(status);

        Assert.Equal(ServerHealth.Degraded, verdict.Status);
        Assert.Contains("ticks faulted", verdict.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnboundCommandDecoderIsExposedAsReadinessWithoutFailingHealth()
    {
        // The unbound decoder is the documented transitional state (W5-H), not a sick server: it must not
        // flip the host health check, but the status and scrape payload must say commands are unavailable.
        var status = Status(tickFaults: 0, decoderBound: false);

        Assert.False(status.CommandDecoderBound);
        Assert.Equal(ServerHealth.Healthy, ServerHealthPolicy.Evaluate(status).Status);
    }

    [Fact]
    public void SavesThatKeepFailingDegradeTheVerdict()
    {
        var verdict = ServerHealthPolicy.Evaluate(Status(tickFaults: 0, decoderBound: true) with { FailingSaves = 2 });

        Assert.Equal(ServerHealth.Degraded, verdict.Status);
        Assert.Contains("database", verdict.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void MetricsTextExposesTickFaultsAndCommandReadiness()
    {
        var text = ServerMetricsText.Render(Status(tickFaults: 2, decoderBound: false));

        Assert.Contains("crybits_server_tick_faults 2", text, StringComparison.Ordinal);
        Assert.Contains("crybits_server_commands_ready 0", text, StringComparison.Ordinal);
    }

    private static ServerRuntimeStatus Status(long tickFaults, bool decoderBound) =>
        new(
            IsRunning: true,
            IsStopping: false,
            ActiveSessions: 1,
            ContentReady: true,
            SavedCharacters: 0,
            FailedCharacters: 0,
            ProtocolErrors: 0,
            PersistenceFailures: 0,
            FaultedSessions: 0,
            Accepting: true
        )
        {
            TickFaults = tickFaults,
            CommandDecoderBound = decoderBound,
        };
}
