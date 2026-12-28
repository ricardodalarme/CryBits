namespace CryBits.Networking.Snapshots;

/// <summary>
/// Decoder limits that bound allocation before any untrusted length is trusted.
/// </summary>
/// <param name="MaxSnapshotBytes">Largest accepted snapshot payload in bytes.</param>
/// <param name="MaxEntitiesPerSection">Largest accepted spawn, update, or despawn count.</param>
/// <param name="MaxComponentsPerEntity">Largest accepted component count in one set.</param>
/// <param name="SpawnPolicy">Required-component policy applied to spawns.</param>
/// <remarks>
/// The defaults are safe for untrusted input. A server may raise a limit for an
/// in-process test, but a public endpoint should keep the protocol ceiling.
/// </remarks>
public readonly record struct SnapshotCodecOptions(
    int MaxSnapshotBytes,
    int MaxEntitiesPerSection,
    int MaxComponentsPerEntity,
    SnapshotSpawnPolicy SpawnPolicy
)
{
    /// <summary>The default decoder limits and replication policy.</summary>
    public static SnapshotCodecOptions Default =>
        new(
            SnapshotCodec.MaxSnapshotBytes,
            MaxEntitiesPerSectionDefault,
            MaxComponentsPerEntityDefault,
            SnapshotSpawnPolicy.Default
        );

    /// <summary>Default entity limit per section.</summary>
    public const int MaxEntitiesPerSectionDefault = 4096;

    /// <summary>Default component limit per entity.</summary>
    public const int MaxComponentsPerEntityDefault = 256;
}
