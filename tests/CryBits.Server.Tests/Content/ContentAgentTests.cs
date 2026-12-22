using System.Diagnostics;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Content;
using CryBits.Server.World;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.LiveContent;

/// <summary>
/// Activation, failure, recovery, filtering, and lifecycle coverage for the live content agent.
/// </summary>
/// <remarks>
/// Every test drives the agent through its public surface and the two ports, so activation is observed
/// exactly as the server observes it: the readiness snapshot, the health record, and the metrics.
/// </remarks>
public sealed class ContentAgentTests
{
    /// <summary>A live revision becomes the readiness snapshot the runtime serves.</summary>
    [Fact]
    public async Task Start_activates_the_live_revision()
    {
        using var metrics = new ContentAgentMetrics();
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder, metrics);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);

        await agent.StartAsync(TestContext.Current.CancellationToken);

        Assert.True(agent.IsReady);
        Assert.Equal(ContentAgentTestKit.RevisionA, agent.LiveRevision);
        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
        Assert.NotNull(readiness.Snapshot);
        Assert.Equal(1, decoder.Calls);
        Assert.Equal(1, metrics.ActivationCount);

        var health = agent.Health;
        Assert.True(health.IsReady);
        Assert.False(health.IsDegraded);
        Assert.Equal(ContentAgentTestKit.RevisionA, health.LiveRevision);
        Assert.Equal(1, health.ActivationCount);
        Assert.Equal(0, health.FailureCount);
        Assert.Null(health.LastFailure);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Nothing live keeps the server not-ready without failing startup.</summary>
    [Fact]
    public async Task Start_without_a_live_revision_stays_not_ready()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder);

        await agent.StartAsync(TestContext.Current.CancellationToken);

        Assert.False(agent.IsReady);
        Assert.Null(readiness.Snapshot);
        Assert.Equal(ContentRevision.Empty, readiness.ContentRevision);
        Assert.Equal(0, decoder.Calls);
        Assert.Equal(0, source.DownloadCalls);
        Assert.False(agent.Health.IsDegraded);

        // A publication after startup still activates without a restart.
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionA, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => agent.IsReady);
        Assert.Equal(ContentAgentTestKit.RevisionA, agent.LiveRevision);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A repeated promotion of the live revision is idempotent.</summary>
    [Fact]
    public async Task Repeated_promotion_of_the_same_revision_is_a_no_op()
    {
        var agent = ContentAgentTestKit.Create(out _, out var source, out var decoder);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);
        var liveReads = source.GetLiveCalls;

        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionA, AffectsLive: true));
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionA, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => source.GetLiveCalls >= liveReads + 2);
        Assert.Equal(1, decoder.Calls);
        Assert.Equal(1, agent.Health.ActivationCount);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A rollback A to B to A activates A again; idempotence only skips the current revision.</summary>
    [Fact]
    public async Task Rollback_activates_the_previous_revision_again()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out _);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA, seed: 1);
        await agent.StartAsync(TestContext.Current.CancellationToken);

        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionB, seed: 2);
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: true));
        await ContentAgentTestKit.WaitUntilAsync(() => agent.LiveRevision == ContentAgentTestKit.RevisionB);

        // A rollback re-promotes A: it differs from the applied revision, so it must be fetched again.
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA, seed: 3);
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionA, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => agent.LiveRevision == ContentAgentTestKit.RevisionA);
        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
        Assert.Equal(3, agent.Health.ActivationCount);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A bundle that does not match its recorded digest keeps the previous revision live.</summary>
    [Fact]
    public async Task Hash_mismatch_keeps_the_previous_revision_and_degrades()
    {
        using var metrics = new ContentAgentMetrics();
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder, metrics);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);

        // The service reports revision B but serves bytes that do not match the recorded digest.
        // Descriptor and payload are installed in one atomic step, otherwise a poll between the two
        // setters can legitimately activate the matching pair and invalidate the assertions below.
        var (otherBytes, _) = ContentAgentTestKit.Bundle(9);
        var (_, recordedHash) = ContentAgentTestKit.Bundle(3);
        var recorded = new LiveContentDescriptor(ContentAgentTestKit.RevisionB, recordedHash);
        source.SetLive(recorded, otherBytes);
        source.Push(new LiveContentChange(recorded.Revision, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => agent.Health.IsDegraded && metrics.FailureCount >= 1);

        Assert.Equal(ContentAgentTestKit.RevisionA, agent.LiveRevision);
        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
        Assert.Equal(1, agent.Health.ActivationCount);
        Assert.True(agent.Health.FailureCount >= 1);
        Assert.Equal(ContentAgentFailureCode.HashMismatch, agent.Health.LastFailure!.Value.Code);
        Assert.True(decoder.Calls >= 1);
        Assert.True(metrics.FailureCount >= 1);

        // A corrected bundle recovers without a restart.
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionB, seed: 4);
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(
            () => agent.LiveRevision == ContentAgentTestKit.RevisionB && !agent.Health.IsDegraded);
        Assert.Equal(2, agent.Health.ActivationCount);
        Assert.Null(agent.Health.LastFailure);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A live revision without a recorded digest is a source failure, not a hash mismatch.</summary>
    [Fact]
    public async Task Missing_bundle_digest_is_a_source_failure()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out _);
        var (bytes, _) = ContentAgentTestKit.Bundle(1);
        source.SetLive(new LiveContentDescriptor(ContentAgentTestKit.RevisionA, ContentHash.Empty), bytes);

        await agent.StartAsync(TestContext.Current.CancellationToken);
        await ContentAgentTestKit.WaitUntilAsync(() => agent.Health.FailureCount > 0);

        Assert.False(agent.IsReady);
        Assert.Null(readiness.Snapshot);
        Assert.Equal(0, source.DownloadCalls);
        Assert.Equal(ContentAgentFailureCode.SourceUnavailable, agent.Health.LastFailure!.Value.Code);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>The metric and the health record count one failure exactly once.</summary>
    [Fact]
    public async Task A_failure_is_counted_once_by_the_metric_and_the_health_record()
    {
        using var metrics = new ContentAgentMetrics();
        // One attempt: the retry is pushed past the end of the test, so the counts cannot move before the stop.
        var hour = (int)TimeSpan.FromHours(1).TotalMilliseconds;
        var agent = ContentAgentTestKit.Create(
            out _,
            out var source,
            out _,
            metrics,
            options => (options.InitialBackoffMilliseconds, options.MaxBackoffMilliseconds) = (hour, hour));
        var (bytes, _) = ContentAgentTestKit.Bundle(1);
        source.SetLive(new LiveContentDescriptor(ContentAgentTestKit.RevisionA, ContentHash.Empty), bytes);

        await agent.StartAsync(TestContext.Current.CancellationToken);
        await ContentAgentTestKit.WaitUntilAsync(() => agent.Health.FailureCount > 0);
        await agent.StopAsync(TestContext.Current.CancellationToken);

        // The loop stopped with the agent, so both counters are frozen and must agree: the metric is
        // recorded before the health snapshot is published, and exactly once per failure.
        Assert.Equal(agent.Health.FailureCount, metrics.FailureCount);
        Assert.Equal(1, metrics.FailureCount);
    }

    /// <summary>A decode failure keeps the previous revision live and records the code.</summary>
    [Fact]
    public async Task Decode_failure_keeps_the_previous_revision()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);

        decoder.Handler = static (_, _, _) => ContentSnapshotDecodeResult.Fail("MalformedSection", "truncated");
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionB, seed: 2);
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => agent.Health.FailureCount > 0);

        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
        Assert.Equal(ContentAgentFailureCode.DecodeFailed, agent.Health.LastFailure!.Value.Code);
        Assert.True(agent.Health.IsDegraded);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A snapshot built for another schema version is rejected before publication.</summary>
    [Fact]
    public async Task Schema_mismatch_is_rejected_before_publish()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);

        decoder.Handler = static (_, _, revision) => ContentSnapshotDecodeResult.Ok(
            new ContentSnapshot(
                revision,
                new ContentSchemaVersion(2),
                DefinitionSet.Empty,
                MapCatalog.Empty,
                AssetCatalog.Empty,
                GameRules.Default,
                LocalizationSet.Empty));
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionB, seed: 2);
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => agent.Health.FailureCount > 0);

        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
        Assert.Equal(ContentAgentFailureCode.SchemaMismatch, agent.Health.LastFailure!.Value.Code);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A snapshot that fails content validation is never published.</summary>
    [Fact]
    public async Task Validation_failure_is_not_published()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);

        // A snapshot whose catalogs reference missing content is invalid, not merely empty.
        decoder.Handler = static (_, _, revision) => ContentSnapshotDecodeResult.Ok(
            new ContentSnapshot(
                revision,
                ContentSchemaVersion.Current,
                new DefinitionSet(
                    new DefinitionCatalog<ClassDefinition>([]),
                    new DefinitionCatalog<ItemDefinition>([]),
                    new DefinitionCatalog<NpcDefinition>(
                    [
                        new NpcDefinition
                        {
                            Id = new ContentId<NpcDefinition>(Guid.Parse("cccccccc-0000-0000-0000-000000000003")),
                            Name = new LocalizationKey("npc.missing.name"),
                            Sprite = new AssetId(Guid.Parse("dddddddd-0000-0000-0000-000000000004")),
                            Behavior = NpcBehavior.Idle,
                            Stats = StatBlock.Zero,
                            Vitals = new Vitals(1, 0, 1, 0),
                            AggroRangeTiles = 1,
                            MovementSpeed = 1,
                            RespawnSeconds = 10,
                        },
                    ]),
                    new DefinitionCatalog<ShopDefinition>([]),
                    new DefinitionCatalog<TilesetDefinition>([])),
                MapCatalog.Empty,
                AssetCatalog.Empty,
                GameRules.Default,
                LocalizationSet.Empty));
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionB, seed: 5);
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => agent.Health.FailureCount > 0);

        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
        Assert.Equal(ContentAgentFailureCode.ValidationFailed, agent.Health.LastFailure!.Value.Code);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A transient download failure is retried with backoff until it succeeds.</summary>
    [Fact]
    public async Task Download_failure_retries_and_recovers()
    {
        var agent = ContentAgentTestKit.Create(out _, out var source, out _);
        var (bytes, hash) = ContentAgentTestKit.Bundle(7);
        source.SetLive(new LiveContentDescriptor(ContentAgentTestKit.RevisionA, hash));
        var attempts = 0;
        source.DownloadHandler = _ =>
        {
            if (Interlocked.Increment(ref attempts) <= 2)
            {
                throw new InvalidOperationException("The content service is unavailable.");
            }

            return Task.FromResult<ReadOnlyMemory<byte>>(bytes);
        };

        await agent.StartAsync(TestContext.Current.CancellationToken);
        await ContentAgentTestKit.WaitUntilAsync(() => agent.IsReady);

        Assert.True(attempts >= 3);
        Assert.Equal(ContentAgentTestKit.RevisionA, agent.LiveRevision);
        Assert.Equal(1, agent.Health.ActivationCount);
        Assert.Null(agent.Health.LastFailure);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A failing live read is retried instead of crashing startup.</summary>
    [Fact]
    public async Task Unavailable_service_keeps_the_agent_running()
    {
        var agent = ContentAgentTestKit.Create(out _, out var source, out _);
        source.GetLiveFailure = new InvalidOperationException("The content service is unavailable.");

        await agent.StartAsync(TestContext.Current.CancellationToken);
        Assert.False(agent.IsReady);
        Assert.True(agent.Health.FailureCount > 0);
        Assert.Equal(ContentAgentFailureCode.SourceUnavailable, agent.Health.LastFailure!.Value.Code);

        // The loop keeps polling: a later successful read still activates.
        source.GetLiveFailure = null;
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await ContentAgentTestKit.WaitUntilAsync(() => agent.IsReady);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Startup returns within the budget when the live read never completes.</summary>
    [Fact]
    public async Task Startup_is_bounded_by_the_startup_budget()
    {
        var agent = ContentAgentTestKit.Create(
            out var readiness,
            out var source,
            out _,
            configure: options => options.StartupBudgetMilliseconds = 200);
        var release = new TaskCompletionSource<LiveContentDescriptor>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        source.GetLiveHandler = _ => release.Task;

        var stopwatch = Stopwatch.StartNew();
        await agent.StartAsync(TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(4),
            FormattableString.Invariant($"Startup took {stopwatch.Elapsed.TotalMilliseconds} ms."));
        Assert.False(agent.IsReady);
        Assert.Null(readiness.Snapshot);

        // The worker is still polling: completing the pending read activates without a restart.
        var (bytes, hash) = ContentAgentTestKit.Bundle(1);
        source.SetLive(new LiveContentDescriptor(ContentAgentTestKit.RevisionA, hash), bytes);
        release.SetResult(new LiveContentDescriptor(ContentAgentTestKit.RevisionA, hash));
        await ContentAgentTestKit.WaitUntilAsync(() => agent.IsReady);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Watch events that do not change the live revision are ignored.</summary>
    [Fact]
    public async Task Watch_ignores_non_live_events()
    {
        using var metrics = new ContentAgentMetrics();
        var agent = ContentAgentTestKit.Create(out _, out var source, out var decoder, metrics);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);

        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: false));
        await ContentAgentTestKit.WaitUntilAsync(() => metrics.IgnoredChangeCount == 1);

        Assert.Equal(1, decoder.Calls);
        Assert.Equal(1, source.DownloadCalls);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A configured endpoint without a token fails startup fast.</summary>
    [Fact]
    public async Task Missing_token_fails_fast()
    {
        var agent = ContentAgentTestKit.Create(
            out _,
            out var source,
            out _,
            configure: options => options.Token = "  ");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => agent.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("bearer token", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.GetLiveCalls);
        Assert.False(agent.IsActive);
    }

    /// <summary>An agent without an endpoint is disabled and leaves content not-ready.</summary>
    [Fact]
    public async Task Missing_endpoint_disables_the_agent()
    {
        var agent = ContentAgentTestKit.Create(
            out _,
            out var source,
            out _,
            configure: options => options.Endpoint = "");

        await agent.StartAsync(TestContext.Current.CancellationToken);

        Assert.False(agent.IsActive);
        Assert.False(agent.IsReady);
        Assert.Equal(0, source.GetLiveCalls);
    }

    /// <summary>Activation work never runs on the caller's thread, which stands in for the tick thread.</summary>
    [Fact]
    public async Task Activation_never_runs_on_the_tick_thread()
    {
        var agent = ContentAgentTestKit.Create(out _, out var source, out var decoder);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);

        var cancellationToken = TestContext.Current.CancellationToken;
        Task startTask = Task.CompletedTask;
        var tickThreadId = 0;
        var thread = new Thread(() =>
        {
            tickThreadId = Environment.CurrentManagedThreadId;
            startTask = agent.StartAsync(cancellationToken);
        })
        {
            Name = "tick",
            IsBackground = true,
        };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "The tick thread did not finish starting the agent.");

        await startTask;
        await ContentAgentTestKit.WaitUntilAsync(() => agent.IsReady);

        Assert.NotEqual(0, tickThreadId);
        Assert.NotEmpty(source.ThreadIds);
        Assert.All(source.ThreadIds, id => Assert.NotEqual(tickThreadId, id));
        Assert.Equal(1, decoder.Calls);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Stopping the agent ends its background work and leaves content readable.</summary>
    [Fact]
    public async Task Stop_ends_background_work()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);
        var downloads = source.DownloadCalls;
        Assert.True(downloads >= 1);

        await agent.StopAsync(TestContext.Current.CancellationToken);
        Assert.False(agent.IsActive);

        // StopAsync awaits the background tasks, so no loop can observe a queued change afterwards.
        // Asserting behaviour (no fetch) is deterministic, unlike waiting on an iterator counter.
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: true));
        await Task.Delay(200, TestContext.Current.CancellationToken);

        Assert.Equal(downloads, source.DownloadCalls);
        Assert.Equal(1, decoder.Calls);

        // The published snapshot is not withdrawn by stopping the agent; it is the last live content.
        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
    }

    /// <summary>An in-flight tick keeps the snapshot it pinned; the next tick sees the new revision.</summary>
    [Fact]
    public async Task Publish_mid_tick_does_not_change_the_running_tick()
    {
        var readiness = new ContentReadinessState();
        var contentA = ContentAgentTestKit.Snapshot(ContentAgentTestKit.RevisionA);
        var contentB = ContentAgentTestKit.Snapshot(ContentAgentTestKit.RevisionB);
        readiness.Publish(contentA);

        var zone = new ZoneState(new ZoneId(Guid.Parse("eeeeeeee-0000-0000-0000-000000000005")), contentA);
        var tick = Tick.Zero;

        zone.BeginTick(tick, ReadinessSnapshot(readiness));
        readiness.Publish(contentB);

        Assert.Equal(ContentAgentTestKit.RevisionA, zone.Content.Revision);
        Assert.Equal(ContentAgentTestKit.RevisionB, readiness.ContentRevision);

        zone.EndTick();
        zone.BeginTick(tick.Next, ReadinessSnapshot(readiness));

        Assert.Equal(ContentAgentTestKit.RevisionB, zone.Content.Revision);
        zone.EndTick();
    }

    private static ContentSnapshot ReadinessSnapshot(ContentReadinessState readiness) =>
        readiness.Snapshot ?? throw new InvalidOperationException("Content is not ready.");
}
