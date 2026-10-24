using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Server.Content;
using CryBits.Server.World;

namespace CryBits.Server.Tests.LiveContent;

/// <summary>
/// Activation, failure, recovery, filtering, and lifecycle coverage for the live content agent.
/// </summary>
/// <remarks>
/// Every test drives the agent through its public surface and the two ports, so activation is observed
/// exactly as the server observes it: the readiness snapshot, the health record, the metrics, and the
/// revision observers.
/// </remarks>
public sealed class ContentAgentTests
{
    /// <summary>A live revision becomes the readiness snapshot and the interest revision.</summary>
    [Fact]
    public async Task Start_activates_the_live_revision()
    {
        using var metrics = new ContentAgentMetrics();
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder, out var observer, metrics);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);

        await agent.StartAsync(TestContext.Current.CancellationToken);

        Assert.True(agent.IsReady);
        Assert.Equal(ContentAgentTestKit.RevisionA, agent.LiveRevision);
        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
        Assert.NotNull(readiness.Snapshot);
        Assert.Equal(ContentAgentTestKit.RevisionA, Assert.Single(observer.Revisions));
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
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder, out _);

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
        var agent = ContentAgentTestKit.Create(out _, out var source, out var decoder, out var observer);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);
        var liveReads = source.GetLiveCalls;

        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionA, AffectsLive: true));
        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionA, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => source.GetLiveCalls >= liveReads + 2);
        Assert.Equal(1, decoder.Calls);
        Assert.Single(observer.Revisions);
        Assert.Equal(1, agent.Health.ActivationCount);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A bundle that does not match its recorded digest keeps the previous revision live.</summary>
    [Fact]
    public async Task Hash_mismatch_keeps_the_previous_revision_and_degrades()
    {
        using var metrics = new ContentAgentMetrics();
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder, out _, metrics);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);

        // The service reports revision B but serves bytes that do not match the recorded digest.
        var (otherBytes, _) = ContentAgentTestKit.Bundle(9);
        var recorded = ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionB, seed: 3);
        source.Bundle = otherBytes;
        source.Push(new LiveContentChange(recorded.Revision, AffectsLive: true));

        await ContentAgentTestKit.WaitUntilAsync(() => agent.Health.IsDegraded);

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

    /// <summary>A decode failure keeps the previous revision live and records the code.</summary>
    [Fact]
    public async Task Decode_failure_keeps_the_previous_revision()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder, out _);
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

    /// <summary>A snapshot that fails content validation is never published.</summary>
    [Fact]
    public async Task Validation_failure_is_not_published()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder, out _);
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
        var agent = ContentAgentTestKit.Create(out _, out var source, out _, out _);
        var (bytes, hash) = ContentAgentTestKit.Bundle(7);
        source.Live = new LiveContentDescriptor(ContentAgentTestKit.RevisionA, hash);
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
        var agent = ContentAgentTestKit.Create(out _, out var source, out _, out _);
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

    /// <summary>Watch events that do not change the live revision are ignored.</summary>
    [Fact]
    public async Task Watch_ignores_non_live_events()
    {
        using var metrics = new ContentAgentMetrics();
        var agent = ContentAgentTestKit.Create(out _, out var source, out var decoder, out _, metrics);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);
        var liveReads = source.GetLiveCalls;

        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: false));
        await ContentAgentTestKit.WaitUntilAsync(() => metrics.IgnoredChangeCount == 1);

        // Give the worker a chance to react if it (incorrectly) treated the event as live-affecting.
        await ContentAgentTestKit.WaitUntilAsync(() => source.GetLiveCalls >= liveReads);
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
        var agent = ContentAgentTestKit.Create(out _, out var source, out var decoder, out var observer);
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
        Assert.NotEqual(tickThreadId, observer.ThreadId);
        Assert.Equal(1, decoder.Calls);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Stopping the agent ends its background work and leaves content readable.</summary>
    [Fact]
    public async Task Stop_ends_background_work()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out var decoder, out _);
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);
        await agent.StartAsync(TestContext.Current.CancellationToken);
        var downloads = source.DownloadCalls;

        await agent.StopAsync(TestContext.Current.CancellationToken);
        Assert.False(agent.IsActive);

        source.Push(new LiveContentChange(ContentAgentTestKit.RevisionB, AffectsLive: true));
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal(downloads, source.DownloadCalls);
        Assert.Equal(1, decoder.Calls);

        // The published snapshot is not withdrawn by stopping the agent; it is the last live content.
        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
    }

    /// <summary>An observer fault cannot roll back an activation that already happened.</summary>
    [Fact]
    public async Task Observer_failure_does_not_roll_back_the_activation()
    {
        var agent = ContentAgentTestKit.Create(out var readiness, out var source, out _, out var observer);
        observer.Failure = new InvalidOperationException("The observer failed.");
        ContentAgentTestKit.Install(source, ContentAgentTestKit.RevisionA);

        await agent.StartAsync(TestContext.Current.CancellationToken);

        Assert.True(agent.IsReady);
        Assert.Equal(ContentAgentTestKit.RevisionA, readiness.ContentRevision);
        Assert.False(agent.Health.IsDegraded);

        await agent.StopAsync(TestContext.Current.CancellationToken);
    }
}
