namespace CryBits.Networking.Snapshots;

/// <summary>
/// Server answer to a keyframe request.
/// </summary>
/// <param name="SendKeyframe">
/// <see langword="true"/> when the journal no longer covers the requested
/// baseline, so a full zone snapshot is required; <see langword="false"/> when a
/// delta from <see cref="BaselineSequence"/> is still possible.
/// </param>
/// <param name="BaselineSequence">Baseline the answer must encode against.</param>
public readonly record struct KeyframeDecision(bool SendKeyframe, uint BaselineSequence);

/// <summary>
/// Decides whether a keyframe request receives a keyframe or a delta.
/// </summary>
public static class KeyframePolicy
{
    /// <summary>Chooses the answer to a keyframe request.</summary>
    /// <param name="request">Request received from the client.</param>
    /// <param name="journalFloorSequence">
    /// Oldest snapshot sequence the server journal still retains, or zero when the
    /// journal has no floor yet.
    /// </param>
    /// <param name="currentSnapshotSequence">Newest snapshot sequence the server built.</param>
    /// <returns>The answer the server must send.</returns>
    /// <remarks>
    /// A client that has applied nothing, asks for a future sequence, or names a
    /// baseline older than the journal floor gets a keyframe. A covered baseline
    /// gets a delta, which is cheaper and keeps the client on the normal path.
    /// </remarks>
    public static KeyframeDecision Decide(
        in KeyframeRequestData request,
        uint journalFloorSequence,
        uint currentSnapshotSequence
    )
    {
        if (request.LastSnapshotSequence == 0)
        {
            return new KeyframeDecision(true, 0);
        }

        if (IsNewer(request.LastSnapshotSequence, currentSnapshotSequence))
        {
            return new KeyframeDecision(true, 0);
        }

        if (journalFloorSequence != 0 && !IsNewerOrEqual(request.LastSnapshotSequence, journalFloorSequence))
        {
            return new KeyframeDecision(true, 0);
        }

        return new KeyframeDecision(false, request.LastSnapshotSequence);
    }

    private static bool IsNewer(uint candidate, uint reference)
    {
        return unchecked((int)(candidate - reference)) > 0;
    }

    private static bool IsNewerOrEqual(uint candidate, uint reference)
    {
        return candidate == reference || IsNewer(candidate, reference);
    }
}
