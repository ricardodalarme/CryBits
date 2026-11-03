using Avalonia.Threading;
using CryBits.Client.UI.Ports;

namespace CryBits.Client.Composition.Ticker;

/// <summary>
/// The UI thread a frame callback must run on.
/// </summary>
/// <remarks>
/// The seam keeps the ticker testable without an Avalonia window: the real implementation uses
/// <see cref="Dispatcher.UIThread"/>, and a headless test records the thread it was called on.
/// </remarks>
public interface IUiThreadDispatcher
{
    /// <summary>Returns whether the calling thread is the UI thread.</summary>
    bool IsCurrentThread { get; }

    /// <summary>Posts an action to the UI thread.</summary>
    /// <param name="action">The action to run.</param>
    void Post(Action action);

    /// <summary>Invokes an action on the UI thread and waits for it.</summary>
    /// <param name="action">The action to run.</param>
    /// <returns>A task that completes after the action ran.</returns>
    Task InvokeAsync(Action action);
}

/// <summary>
/// The Avalonia dispatcher as an <see cref="IUiThreadDispatcher"/>.
/// </summary>
public sealed class AvaloniaUiThreadDispatcher : IUiThreadDispatcher
{
    /// <summary>The shared instance.</summary>
    public static AvaloniaUiThreadDispatcher Instance { get; } = new();

    /// <inheritdoc />
    public bool IsCurrentThread => Dispatcher.UIThread.CheckAccess();

    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Dispatcher.UIThread.Post(action);
    }

    /// <inheritdoc />
    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        return IsCurrentThread
            ? Run(action)
            : Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    private static Task Run(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Drives the game screen's frame update on the UI thread.
/// </summary>
/// <remarks>
/// <para>
/// The client event stream is single-threaded. The host drains it and publishes the replica on the client
/// loop, then this ticker invokes <c>GameViewModel.Pump</c> on the UI thread; the view model rejects a
/// background call itself, so a mis-wired ticker fails loudly instead of corrupting the bound state.
/// </para>
/// <para>
/// The host owns the cadence: <see cref="Tick"/> is called once per client frame after the session drain.
/// There is no independent timer, because a timer would let the screen read a replica the host had not
/// finished publishing.
/// </para>
/// </remarks>
public sealed class UiThreadGameFrameTicker : IGameFrameTicker, IDisposable
{
    private readonly IUiThreadDispatcher _dispatcher;
    private Action? _onFrame;
    private bool _disposed;

    /// <summary>Creates the ticker.</summary>
    /// <param name="dispatcher">The UI thread dispatcher.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dispatcher"/> is <see langword="null"/>.</exception>
    public UiThreadGameFrameTicker(IUiThreadDispatcher dispatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    /// <inheritdoc />
    public bool IsRunning => _onFrame is not null;

    /// <summary>The number of frames the host delivered.</summary>
    public long Frames { get; private set; }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Start(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_dispatcher.IsCurrentThread)
        {
            throw new InvalidOperationException(
                "The game frame ticker must be started on the Avalonia UI thread.");
        }

        _onFrame = onFrame;
    }

    /// <inheritdoc />
    public void Stop() => _onFrame = null;

    /// <summary>Runs one frame immediately on the UI thread.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Tick()
    {
        if (!_dispatcher.IsCurrentThread)
        {
            throw new InvalidOperationException(
                "GameViewModel.Pump must run on the Avalonia UI thread; marshal the client-loop update first.");
        }

        if (_onFrame is { } callback)
        {
            Frames++;
            callback();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
