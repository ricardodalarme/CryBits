namespace CryBits.Server.Composition;

/// <summary>
/// The health verdict the host exposes.
/// </summary>
public enum ServerHealth
{
    /// <summary>The graph is running and content is ready.</summary>
    Healthy = 0,

    /// <summary>The graph is running but a non-fatal capability is missing.</summary>
    Degraded = 1,

    /// <summary>The graph is not running or is shutting down.</summary>
    Unhealthy = 2,
}

/// <summary>
/// Derives the host health verdict from a runtime status snapshot.
/// </summary>
/// <remarks>
/// The policy is pure so the host endpoint and the tests agree on exactly which conditions read as
/// unhealthy: a stopped graph, a stopping graph, a faulted accept loop, or a failed shutdown flush.
/// </remarks>
public static class ServerHealthPolicy
{
    /// <summary>Evaluates a status snapshot.</summary>
    /// <param name="status">The runtime status.</param>
    /// <returns>The verdict and a human-readable description.</returns>
    public static (ServerHealth Status, string Description) Evaluate(ServerRuntimeStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        if (status.IsStopping)
        {
            return (ServerHealth.Unhealthy, "The server is shutting down.");
        }

        if (!status.Accepting)
        {
            return (ServerHealth.Unhealthy, "The server is not admitting sessions.");
        }

        if (!status.IsRunning)
        {
            return (ServerHealth.Unhealthy, "The server graph is not running.");
        }

        if (status.FaultedSessions > 0)
        {
            return (
                ServerHealth.Degraded,
                "The server is running but one or more sessions faulted and were drained.");
        }

        if (status.TickFaults > 0)
        {
            return (
                ServerHealth.Degraded,
                "The server is running but one or more authoritative ticks faulted.");
        }

        if (status.FailingSaves > 0)
        {
            return (
                ServerHealth.Degraded,
                "The server is running but the database refuses saves; they are kept and retried.");
        }

        if (!string.IsNullOrEmpty(status.LastBackupProblem))
        {
            return (
                ServerHealth.Degraded,
                "The server is running but the last backup failed: " + status.LastBackupProblem);
        }

        return status.ContentReady
            ? (ServerHealth.Healthy, "The server is running with live content.")
            : (ServerHealth.Degraded, "The server is running but content is not ready.");
    }
}
