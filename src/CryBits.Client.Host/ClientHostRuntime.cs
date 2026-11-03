using CryBits.Client.Composition;
using CryBits.Client.Composition.Audio;
using CryBits.Client.Composition.Session;
using CryBits.Client.Composition.Ticker;
using CryBits.Client.Host.Lifecycle;
using CryBits.Client.UI.Ports;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CryBits.Client.Host;

/// <summary>
/// The hosted client loop and lifecycle.
/// </summary>
/// <remarks>
/// <para>
/// Startup runs the registered steps in <see cref="ClientStartupStage"/> order, then starts one frame loop.
/// Each frame drains the session on the client owner thread, then dispatches the game screen update to the
/// Avalonia UI thread (ADR-044): the event stream is single-threaded, so the screen never races the host.
/// </para>
/// <para>
/// Shutdown is idempotent and bounded. It runs every registered step even when one fails, so a failed
/// content flush cannot leave the transport open or an audio device alive; the failures are then surfaced
/// as one <see cref="ClientShutdownException"/>. A second call is a no-op.
/// </para>
/// </remarks>
public sealed class ClientHostRuntime : IHostedService, IAsyncDisposable
{
    private readonly ClientCompositionOptions _options;
    private readonly IReadOnlyList<IClientStartupStep> _startup;
    private readonly IReadOnlyList<IClientShutdownStep> _shutdown;
    private readonly LiveClientSession _session;
    private readonly AudioHost _audio;
    private readonly IGameFrameTicker _ticker;
    private readonly IClientThreadDispatcher _thread;
    private readonly IUiThreadDispatcher _ui;
    private readonly ILogger<ClientHostRuntime> _logger;
    private readonly CancellationTokenSource _lifetime = new();

    private Task? _loop;
    private int _started;
    private int _stopped;
    private int _disposed;

    /// <summary>Creates the runtime.</summary>
    /// <param name="options">The client options.</param>
    /// <param name="startup">The startup steps.</param>
    /// <param name="shutdown">The shutdown steps.</param>
    /// <param name="session">The live session.</param>
    /// <param name="audio">The audio host.</param>
    /// <param name="ticker">The frame ticker the game screen registers with.</param>
    /// <param name="thread">The client owner thread.</param>
    /// <param name="ui">The Avalonia UI thread.</param>
    /// <param name="logger">The logger.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public ClientHostRuntime(
        ClientCompositionOptions options,
        IEnumerable<IClientStartupStep> startup,
        IEnumerable<IClientShutdownStep> shutdown,
        LiveClientSession session,
        AudioHost audio,
        IGameFrameTicker ticker,
        IClientThreadDispatcher thread,
        IUiThreadDispatcher ui,
        ILogger<ClientHostRuntime> logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
        _ticker = ticker ?? throw new ArgumentNullException(nameof(ticker));
        _thread = thread ?? throw new ArgumentNullException(nameof(thread));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(shutdown);

        _startup = [.. startup.OrderBy(static step => step.Stage)];
        _shutdown = [.. shutdown];
    }

    /// <summary>Returns whether startup completed.</summary>
    public bool IsStarted => Volatile.Read(ref _started) != 0;

    /// <summary>Returns whether shutdown ran.</summary>
    public bool IsStopped => Volatile.Read(ref _stopped) != 0;

    /// <summary>The startup step names, in execution order.</summary>
    public IReadOnlyList<string> StartupOrder => [.. _startup.Select(static step => step.Name)];

    /// <summary>The shutdown step names, in execution order.</summary>
    public IReadOnlyList<string> ShutdownOrder => [.. _shutdown.Select(static step => step.Name)];

    /// <summary>The number of frames the loop completed.</summary>
    public long Frames { get; private set; }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.Host.ShutdownTimeoutSeconds));

        foreach (IClientStartupStep step in _startup)
        {
            timeout.Token.ThrowIfCancellationRequested();
            try
            {
                await step.ExecuteAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new ClientStartupException(step.Name, exception);
            }
        }

        _loop = Task.Run(() => LoopAsync(_lifetime.Token), CancellationToken.None);
        _logger.LogInformation(
            "Client started: {Steps}.",
            string.Join(" -> ", _startup.Select(static step => step.Name)));
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        var failures = new List<ClientShutdownFailure>();

        // The budget starts before the loop join, so a wedged frame cannot push the whole shutdown past the
        // configured deadline.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.Host.ShutdownTimeoutSeconds));

        // A stop before a completed start still releases whatever started; the step list is safe to run
        // because every step tolerates an object that was never started.
        await _lifetime.CancelAsync().ConfigureAwait(false);

        if (_loop is not null)
        {
            try
            {
                await _loop.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                failures.Add(
                    new ClientShutdownFailure(
                        "frame-loop",
                        new TimeoutException("The client frame loop did not stop within the shutdown budget.")));
            }
        }

        foreach (IClientShutdownStep step in _shutdown)
        {
            try
            {
                await step.ExecuteAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                failures.Add(new ClientShutdownFailure(step.Name, exception));
                _logger.LogError(exception, "Client shutdown step {Step} failed.", step.Name);
            }
        }

        _logger.LogInformation(
            "Client stopped: {Steps}.",
            string.Join(" -> ", _shutdown.Select(static step => step.Name)));

        if (failures.Count > 0)
        {
            throw new ClientShutdownException(failures);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromMilliseconds(_options.Host.FrameIntervalMilliseconds);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _thread.InvokeAsync(() =>
                {
                    _session.Pump();
                    _audio.Update();
                }).ConfigureAwait(false);

                if (_ticker.IsRunning && _ticker is UiThreadGameFrameTicker uiTicker)
                {
                    await _ui.InvokeAsync(uiTicker.Tick).ConfigureAwait(false);
                }

                Frames++;
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                // A frame failure must not take the process down silently. The loop logs and keeps the
                // cadence: one bad frame does not invalidate the session, and a persistent fault is visible.
                _logger.LogError(exception, "The client frame loop failed; the frame was skipped.");
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// A startup step that failed.
/// </summary>
/// <param name="step">The step name.</param>
/// <param name="inner">The failure.</param>
public sealed class ClientStartupException(string step, Exception inner)
    : Exception("The client startup step '" + step + "' failed.", inner)
{
    /// <summary>The step that failed.</summary>
    public string Step { get; } = step;
}

/// <summary>
/// One shutdown step that failed.
/// </summary>
/// <param name="Step">The step name.</param>
/// <param name="Error">The failure.</param>
public sealed record ClientShutdownFailure(string Step, Exception Error);

/// <summary>
/// One or more shutdown steps failed.
/// </summary>
/// <remarks>
/// The step list already ran to completion, so this exception reports a real, partial cleanup rather than
/// an aborted shutdown.
/// </remarks>
public sealed class ClientShutdownException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="failures">The failed steps.</param>
    public ClientShutdownException(IReadOnlyList<ClientShutdownFailure> failures)
        : base(
            "The client shutdown did not complete: "
            + string.Join(", ", failures.Select(static failure => failure.Step)))
    {
        Failures = failures;
    }

    /// <summary>The failed steps, in execution order.</summary>
    public IReadOnlyList<ClientShutdownFailure> Failures { get; }
}
