namespace CryBits.Server.Replication;

/// <summary>
/// What one zone's event fan-out did.
/// </summary>
/// <param name="Consumed">The facts the fan-out drained from the zone's whole-tick batch.</param>
/// <param name="Dropped">The facts the batch's per-type capacity refused before the fan-out saw them.</param>
/// <param name="Faulted">Whether at least one observer's emission threw.</param>
/// <remarks>
/// The result is diagnostic data. A fault is reported, not thrown: the zone already committed its tick and
/// the other observers of the zone must still receive their facts, so one broken outbound lane cannot abort
/// the tick or starve its peers.
/// </remarks>
public readonly record struct EventFanOutResult(int Consumed, int Dropped, bool Faulted)
{
    /// <summary>Whether the fan-out had any work at all.</summary>
    public bool HasWork => Consumed != 0;
}
