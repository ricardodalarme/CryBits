using CryBits.Client.Composition;
using CryBits.Client.Composition.Audio;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.Composition.Shell;
using CryBits.Client.Composition.Ticker;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.Views.Controls;
using Microsoft.Extensions.Logging;

namespace CryBits.Client.Host.Lifecycle;

/// <summary>
/// One ordered startup action.
/// </summary>
/// <remarks>
/// A stage orders the coarse phases; steps within a stage run in registration order. The host runs them
/// sequentially, so a later step may rely on everything an earlier one started.
/// </remarks>
public interface IClientStartupStep
{
    /// <summary>The step name, used in logs and order assertions.</summary>
    string Name { get; }

    /// <summary>The coarse phase the step belongs to.</summary>
    ClientStartupStage Stage { get; }

    /// <summary>Runs the step.</summary>
    /// <param name="ct">Cancels startup.</param>
    /// <returns>A task that completes when the step is done.</returns>
    Task ExecuteAsync(CancellationToken ct);
}

/// <summary>
/// One ordered shutdown action.
/// </summary>
/// <remarks>
/// The shutdown order is explicit and not derived from startup: an input source is stopped before the
/// runtime drains, the content store flushes before the transport closes, and the transport closes before a
/// device is disposed.
/// </remarks>
public interface IClientShutdownStep
{
    /// <summary>The step name, used in logs and order assertions.</summary>
    string Name { get; }

    /// <summary>Runs the step.</summary>
    /// <param name="ct">Cancels the step after the shutdown budget.</param>
    /// <returns>A task that completes when the step is done.</returns>
    Task ExecuteAsync(CancellationToken ct);
}

/// <summary>
/// The coarse startup phases, in execution order.
/// </summary>
public enum ClientStartupStage
{
    /// <summary>The content cache directory and local snapshot.</summary>
    ContentCache = 0,

    /// <summary>The transport and the protocol handshake.</summary>
    Transport = 1,

    /// <summary>The content download and activation.</summary>
    Content = 2,

    /// <summary>Zone entry and the client runtime.</summary>
    World = 3,

    /// <summary>The input sources and the client loop.</summary>
    Input = 4,

    /// <summary>The audio device, constructed on the owner thread.</summary>
    Audio = 5,

    /// <summary>The Avalonia window.</summary>
    Shell = 6,
}

/// <summary>
/// Tracks whether gameplay input may still emit commands.
/// </summary>
/// <remarks>
/// Shutdown stops input before the runtime drains, so a command created after the drain started is never
/// sent on a closing transport. The controller is a plain flag; the input router reads it.
/// </remarks>
public sealed class ClientInputController
{
    /// <summary>Returns whether input is still accepted.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Marks input as running.</summary>
    public void Start() => IsRunning = true;

    /// <summary>Marks input as stopped.</summary>
    public void Stop() => IsRunning = false;
}

/// <summary>
/// The default startup steps of a client host.
/// </summary>
/// <remarks>
/// The protocol connect, handshake, content download, and zone entry happen when the player logs in from
/// the shell; credentials never live in configuration, so the host cannot perform them unattended. The
/// startup steps therefore bring up everything that must exist before the login screen: the content cache,
/// the client loop, audio on its owner thread, and the window. <see cref="LiveClientSession"/> owns the
/// protocol order once the player submits credentials.
/// </remarks>
public sealed class DefaultClientStartupSteps : IReadOnlyList<IClientStartupStep>
{
    private readonly IClientStartupStep[] _steps;

    /// <summary>Creates the steps.</summary>
    /// <param name="store">The content file store.</param>
    /// <param name="content">The active content catalog.</param>
    /// <param name="loader">The snapshot loader.</param>
    /// <param name="session">The live session.</param>
    /// <param name="audio">The audio host.</param>
    /// <param name="shell">The shell.</param>
    /// <param name="input">The input controller.</param>
    /// <param name="thread">The client owner thread.</param>
    /// <param name="logger">The logger.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public DefaultClientStartupSteps(
        ContentFileStore store,
        CryBits.Client.Composition.Assets.ActiveContent content,
        IContentSnapshotLoader loader,
        LiveClientSession session,
        AudioHost audio,
        IClientShell shell,
        ClientInputController input,
        IClientThreadDispatcher thread,
        ILogger<DefaultClientStartupSteps> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(logger);

        _steps =
        [
            new Step(
                "content-cache",
                ClientStartupStage.ContentCache,
                async ct =>
                {
                    Directory.CreateDirectory(store.Root);
                    await store.FlushAsync(ct).ConfigureAwait(false);

                    CryBits.Client.Composition.Content.ContentSnapshotLoadResult loaded =
                        await loader.LoadAsync(default, ct).ConfigureAwait(false);
                    if (loaded.Success && loaded.Snapshot is not null)
                    {
                        content.Activate(loaded.Snapshot);
                        logger.LogInformation(
                            "Activated content revision {Revision} from local content.",
                            loaded.Revision);
                    }
                    else
                    {
                        logger.LogWarning("No content is available yet: {Error}", loaded.Error);
                    }
                }),
            new Step(
                "session",
                ClientStartupStage.Transport,
                ct =>
                {
                    // The transport is opened by the first login. Starting the object here proves the
                    // session is composed; nothing dials until credentials are submitted.
                    _ = ct;
                    _ = session.Session.State;
                    return Task.CompletedTask;
                }),
            new Step(
                "input",
                ClientStartupStage.Input,
                _ =>
                {
                    input.Start();
                    return Task.CompletedTask;
                }),
            new Step(
                "audio",
                ClientStartupStage.Audio,
                async ct => await thread.InvokeAsync(audio.Start).WaitAsync(ct).ConfigureAwait(false)),
            new Step(
                "shell",
                ClientStartupStage.Shell,
                ct => shell.ShowAsync(ct)),
        ];
    }

    /// <inheritdoc />
    public int Count => _steps.Length;

    /// <inheritdoc />
    public IClientStartupStep this[int index] => _steps[index];

    /// <inheritdoc />
    public IEnumerator<IClientStartupStep> GetEnumerator() => ((IEnumerable<IClientStartupStep>)_steps).GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    private sealed class Step(string name, ClientStartupStage stage, Func<CancellationToken, Task> execute)
        : IClientStartupStep
    {
        public string Name => name;

        public ClientStartupStage Stage => stage;

        public Task ExecuteAsync(CancellationToken ct) => execute(ct);
    }
}

/// <summary>
/// The default shutdown steps of a client host.
/// </summary>
/// <remarks>
/// The order is fixed: stop input, drain the runtime, flush the content store, close the transport, then
/// dispose the renderer and the audio device. Audio disposal is marshalled to its owner thread by
/// <see cref="AudioHost"/>.
/// </remarks>
public sealed class DefaultClientShutdownSteps : IReadOnlyList<IClientShutdownStep>
{
    private readonly IClientShutdownStep[] _steps;

    /// <summary>Creates the steps.</summary>
    /// <param name="input">The input controller.</param>
    /// <param name="session">The live session.</param>
    /// <param name="store">The content file store.</param>
    /// <param name="viewport">The viewport host.</param>
    /// <param name="audio">The audio host.</param>
    /// <param name="ticker">The frame ticker.</param>
    /// <param name="shell">The shell.</param>
    /// <param name="options">The composition options, including the drain frame count.</param>
    /// <param name="logger">The logger.</param>
    public DefaultClientShutdownSteps(
        ClientInputController input,
        LiveClientSession session,
        ContentFileStore store,
        IGameViewportHost viewport,
        AudioHost audio,
        IGameFrameTicker ticker,
        IClientShell shell,
        ClientCompositionOptions options,
        ILogger<DefaultClientShutdownSteps> logger)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(ticker);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(logger);

        _steps =
        [
            new Step(
                "stop-input",
                _ =>
                {
                    input.Stop();
                    return Task.CompletedTask;
                }),
            new Step(
                "drain-runtime",
                _ =>
                {
                    ticker.Stop();

                    for (var frame = 0; frame < options.Host.ShutdownDrainFrames; frame++)
                    {
                        session.Pump();
                    }

                    return Task.CompletedTask;
                }),
            new Step(
                "flush-content",
                async ct => await store.FlushAsync(ct).ConfigureAwait(false)),
            new Step(
                "close-transport",
                async ct => await session.DisconnectAsync(ct).ConfigureAwait(false)),
            new Step(
                "destroy-viewport",
                _ =>
                {
                    viewport.Destroy();
                    return Task.CompletedTask;
                }),
            new Step(
                "dispose-audio",
                async _ => await audio.DisposeAsync().ConfigureAwait(false)),
            new Step(
                "close-shell",
                async ct => await shell.CloseAsync(ct).ConfigureAwait(false)),
        ];
    }

    /// <inheritdoc />
    public int Count => _steps.Length;

    /// <inheritdoc />
    public IClientShutdownStep this[int index] => _steps[index];

    /// <inheritdoc />
    public IEnumerator<IClientShutdownStep> GetEnumerator() =>
        ((IEnumerable<IClientShutdownStep>)_steps).GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    private sealed class Step(string name, Func<CancellationToken, Task> execute) : IClientShutdownStep
    {
        public string Name => name;

        public Task ExecuteAsync(CancellationToken ct) => execute(ct);
    }
}
