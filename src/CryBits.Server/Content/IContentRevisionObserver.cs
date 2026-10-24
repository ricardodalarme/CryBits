using CryBits.Core.Ids;

namespace CryBits.Server.Content;

/// <summary>
/// A narrow seam the content agent notifies after a revision is published.
/// </summary>
/// <remarks>
/// <para>
/// The agent must never reach into the tick loop. An observer is the only way it announces a new live
/// revision, and observers run on the agent's background worker, never on the tick thread.
/// </para>
/// <para>
/// Interest management derives the revision it simulates from the zone's pinned
/// <c>ZoneState.Content</c>, which the tick pipeline replaces at a tick boundary, so zone interest
/// follows an activation without a push. The seam exists for pre-warming and for tests that assert the
/// exact revision the agent published.
/// </para>
/// </remarks>
public interface IContentRevisionObserver
{
    /// <summary>Called after a new snapshot is published, with the revision that is now live.</summary>
    /// <param name="revision">The newly published revision.</param>
    void OnContentRevisionActivated(ContentRevision revision);
}
