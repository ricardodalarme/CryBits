using CryBits.Client.Composition;
using CryBits.Client.Composition.Audio;
using CryBits.Client.Composition.Ticker;
using CryBits.Client.Host;
using CryBits.Client.Host.Lifecycle;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Client.Host.Tests;

/// <summary>Verifies the documented startup and shutdown order.</summary>
public sealed class ClientLifecycleTests
{
    [Fact]
    public async Task Startup_runs_steps_in_stage_order()
    {
        var recorded = new List<string>();
        var steps = new IClientStartupStep[]
        {
            new FakeStartup("shell", ClientStartupStage.Shell, recorded),
            new FakeStartup("content", ClientStartupStage.ContentCache, recorded),
            new FakeStartup("connect", ClientStartupStage.Transport, recorded),
            new FakeStartup("audio", ClientStartupStage.Audio, recorded),
        };

        await using var runtime = Build(steps, [], out _);
        await runtime.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["content", "connect", "audio", "shell"], recorded);
        Assert.True(runtime.IsStarted);

        await runtime.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Shutdown_runs_the_documented_order_and_is_idempotent()
    {
        var recorded = new List<string>();
        var steps = new IClientShutdownStep[]
        {
            new FakeShutdown("stop-input", recorded),
            new FakeShutdown("drain", recorded),
            new FakeShutdown("flush", recorded),
            new FakeShutdown("transport", recorded),
            new FakeShutdown("audio", recorded),
        };

        await using var runtime = Build([], steps, out _);
        await runtime.StartAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);
        await runtime.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["stop-input", "drain", "flush", "transport", "audio"], recorded);
        Assert.True(runtime.IsStopped);
    }

    [Fact]
    public async Task A_failed_flush_is_surfaced_and_the_remaining_steps_still_run()
    {
        var recorded = new List<string>();
        var steps = new IClientShutdownStep[]
        {
            new FakeShutdown("stop-input", recorded),
            new ThrowingShutdown("flush", recorded),
            new FakeShutdown("transport", recorded),
        };

        await using var runtime = Build([], steps, out _);
        await runtime.StartAsync(TestContext.Current.CancellationToken);

        ClientShutdownException failure = await Assert.ThrowsAsync<ClientShutdownException>(
            () => runtime.StopAsync(TestContext.Current.CancellationToken));

        Assert.Equal(["stop-input", "flush", "transport"], recorded);
        Assert.Single(failure.Failures);
        Assert.Equal("flush", failure.Failures[0].Step);
    }

    [Fact]
    public async Task Shutdown_is_bounded_by_the_configured_timeout()
    {
        var recorded = new List<string>();
        var steps = new IClientShutdownStep[]
        {
            new BlockingShutdown("flush", recorded),
            new FakeShutdown("transport", recorded),
        };

        await using var runtime = Build([], steps, out _, shutdownSeconds: 1);
        await runtime.StartAsync(TestContext.Current.CancellationToken);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await runtime.StopAsync(TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), "shutdown exceeded its bound");
        Assert.Equal(["flush-blocked", "transport"], recorded);
    }

    [Fact]
    public void Startup_order_is_exposed_before_the_loop_runs()
    {
        var steps = new IClientStartupStep[]
        {
            new FakeStartup("content", ClientStartupStage.ContentCache, []),
            new FakeStartup("connect", ClientStartupStage.Transport, []),
            new FakeStartup("shell", ClientStartupStage.Shell, []),
        };

        var runtime = Build(steps, [], out _);

        Assert.Equal(["content", "connect", "shell"], runtime.StartupOrder);
    }

    private static ClientHostRuntime Build(
        IClientStartupStep[] startup,
        IClientShutdownStep[] shutdown,
        out ClientCompositionOptions options,
        int shutdownSeconds = 15)
    {
        options = HostTestKit.OnlineOptions() with
        {
            Host = new ClientHostOptions
            {
                Headless = true,
                ShutdownTimeoutSeconds = shutdownSeconds,
                FrameIntervalMilliseconds = 10,
            },
        };

        return new ClientHostRuntime(
            options,
            startup,
            shutdown,
            HostTestKit.Session(options),
            HostTestKit.SilentAudio(options),
            new HostTestKit.NullFrameTicker(),
            InlineClientThreadDispatcher.Instance,
            new HostTestKit.RecordingUiDispatcher(),
            NullLogger<ClientHostRuntime>.Instance);
    }

    private sealed class FakeStartup(string name, ClientStartupStage stage, List<string> recorded)
        : IClientStartupStep
    {
        public string Name => name;

        public ClientStartupStage Stage => stage;

        public Task ExecuteAsync(CancellationToken ct)
        {
            recorded.Add(name);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeShutdown(string name, List<string> recorded) : IClientShutdownStep
    {
        public string Name => name;

        public Task ExecuteAsync(CancellationToken ct)
        {
            recorded.Add(name);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingShutdown(string name, List<string> recorded) : IClientShutdownStep
    {
        public string Name => name;

        public Task ExecuteAsync(CancellationToken ct)
        {
            recorded.Add(name);
            throw new InvalidOperationException("The content flush failed on purpose.");
        }
    }

    private sealed class BlockingShutdown(string name, List<string> recorded) : IClientShutdownStep
    {
        public string Name => name;

        public async Task ExecuteAsync(CancellationToken ct)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                recorded.Add(name);
            }
            catch (OperationCanceledException)
            {
                recorded.Add(name + "-blocked");
            }
        }
    }
}
