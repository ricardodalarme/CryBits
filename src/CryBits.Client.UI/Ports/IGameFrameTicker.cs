namespace CryBits.Client.UI.Ports;

/// <summary>
/// Drives the game screen's per-frame state update.
/// </summary>
/// <remarks>
/// <para>
/// The ticker is the seam between the host's client loop and the Avalonia screen. The game view starts it
/// when the screen is attached and stops it when the screen leaves the tree; the implementation decides
/// when and how often the callback runs.
/// </para>
/// <para>
/// <b>W8-H contract.</b> The client event stream is single-threaded, so a real ticker must marshal onto the
/// Avalonia UI thread before invoking the callback: drain the stream and publish the replica on the client
/// loop, then dispatch the screen update. The default <see cref="HostDrivenGameFrameTicker"/> does nothing
/// and leaves the cadence to the host, which must call <see cref="ViewModels.GameViewModel.Pump"/> itself
/// on the UI thread after it drains the stream.
/// </para>
/// </remarks>
public interface IGameFrameTicker
{
    /// <summary>Returns whether the ticker is currently driving callbacks.</summary>
    bool IsRunning { get; }

    /// <summary>Starts driving the callback.</summary>
    /// <param name="onFrame">The callback to invoke once per frame; it must run on the UI thread.</param>
    void Start(Action onFrame);

    /// <summary>Stops driving callbacks and forgets the callback.</summary>
    void Stop();
}

/// <summary>
/// The ticker used when the host owns the client loop.
/// </summary>
/// <remarks>
/// It only records whether the screen wants frames. The client host calls
/// <see cref="ViewModels.GameViewModel.Pump"/> from its own loop on the UI thread; a host that prefers a
/// dispatcher timer implements <see cref="IGameFrameTicker"/> instead.
/// </remarks>
public sealed class HostDrivenGameFrameTicker : IGameFrameTicker
{
    private Action? _onFrame;

    /// <inheritdoc />
    public bool IsRunning => _onFrame is not null;

    /// <inheritdoc />
    public void Start(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);

        _onFrame = onFrame;
    }

    /// <inheritdoc />
    public void Stop() => _onFrame = null;
}
