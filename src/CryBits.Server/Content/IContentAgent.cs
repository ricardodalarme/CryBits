using CryBits.Core.Ids;

namespace CryBits.Server.Content;

/// <summary>
/// The content agent that keeps a live immutable snapshot published.
/// </summary>
/// <remarks>
/// The runtime owns the lifecycle and calls <see cref="StartAsync"/> before it binds a listener and
/// <see cref="StopAsync"/> during shutdown. An agent that is not ready leaves zone entry closed; it never
/// fails the host because a publisher has not promoted a revision.
/// </remarks>
public interface IContentAgent
{
    /// <summary>Whether a live snapshot is published and playable.</summary>
    bool IsReady { get; }

    /// <summary>The live content revision, or <see cref="ContentRevision.Empty"/> before the first publish.</summary>
    ContentRevision LiveRevision { get; }

    /// <summary>Starts fetching and watching the live revision.</summary>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>A task that completes when the agent is running.</returns>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops the agent and releases its subscription.</summary>
    /// <param name="cancellationToken">Cancels shutdown.</param>
    /// <returns>A task that completes when the agent is stopped.</returns>
    Task StopAsync(CancellationToken cancellationToken = default);
}
