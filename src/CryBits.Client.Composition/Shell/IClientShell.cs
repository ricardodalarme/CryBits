namespace CryBits.Client.Composition.Shell;

/// <summary>
/// The window the client shows after startup reaches the world.
/// </summary>
/// <remarks>
/// <para>
/// The host only calls two members, so a headless verification run and a desktop run share one startup and
/// shutdown order. The window owns no gameplay state; it is a view over the container the host already
/// composed.
/// </para>
/// <para>
/// <b>Deferred scope.</b> W8-G's <c>App</c> builds its own container through <c>ClientUiComposition.Build</c>,
/// so it cannot yet be handed the live client ports composed here. The default implementation therefore
/// records the request instead of opening a second, disconnected window. Replacing it needs one W8-G hook
/// that accepts an <see cref="IServiceProvider"/>; the startup order does not change.
/// </para>
/// </remarks>
public interface IClientShell
{
    /// <summary>Returns whether a window was requested.</summary>
    bool ShowRequested { get; }

    /// <summary>Requests the game window.</summary>
    /// <param name="ct">Cancels the request.</param>
    /// <returns>A task that completes when the window is up.</returns>
    Task ShowAsync(CancellationToken ct);

    /// <summary>Requests the window to close.</summary>
    /// <param name="ct">Cancels the close.</param>
    /// <returns>A task that completes when the window is gone.</returns>
    Task CloseAsync(CancellationToken ct);
}

/// <summary>
/// The shell used until the Avalonia application accepts an injected container.
/// </summary>
/// <remarks>
/// It records that a window was requested and never opens one. A headless run and a desktop run without the
/// W8-G hook therefore behave identically and neither pretends a disconnected window is the live client.
/// </remarks>
public sealed class DeferredClientShell : IClientShell
{
    /// <inheritdoc />
    public bool ShowRequested { get; private set; }

    /// <summary>The number of show requests.</summary>
    public int ShowCount { get; private set; }

    /// <summary>The number of close requests.</summary>
    public int CloseCount { get; private set; }

    /// <inheritdoc />
    public Task ShowAsync(CancellationToken ct)
    {
        ShowRequested = true;
        ShowCount++;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task CloseAsync(CancellationToken ct)
    {
        CloseCount++;
        return Task.CompletedTask;
    }
}
