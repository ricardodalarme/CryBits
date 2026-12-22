using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Read-only view of an observer that a bandwidth policy may consult.
/// </summary>
/// <remarks>
/// The planner never mutates the observer. <see cref="KnownEntities"/> is a
/// visibility input; flipping it while a snapshot is being encoded would change
/// what the client is believed to know mid-frame.
/// </remarks>
public interface ISnapshotObserver
{
    /// <summary>The alias of the observer's own player.</summary>
    WireEntityId LocalPlayer { get; }

    /// <summary>Aliases of party members, if any.</summary>
    IReadOnlyCollection<WireEntityId> Party { get; }

    /// <summary>Aliases the observer currently knows about.</summary>
    IReadOnlyCollection<WireEntityId> KnownEntities { get; }

    /// <summary>Returns whether the observer is on the reduced snapshot budget.</summary>
    bool IsSlowClient { get; }

    /// <summary>Returns the entity's distance from the observer in chunks.</summary>
    /// <param name="id">Entity alias.</param>
    /// <returns>A non-negative distance; zero means the observer's own chunk.</returns>
    int DistanceChunks(WireEntityId id);
}
