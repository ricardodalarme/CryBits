using CryBits.Networking.Snapshots;

namespace CryBits.Server.Replication;

/// <summary>
/// Data-driven party visibility rule applied to a chunk interest set.
/// </summary>
/// <remarks>
/// <para>
/// A party member is visible outside the observer's own chunk square while its chunk is at most
/// <see cref="ExtensionChunks"/> chunks beyond that square. The rule is data: the manager never
/// hardcodes a party radius, and <see cref="Disabled"/> turns the extension off without changing the
/// base square.
/// </para>
/// <para>
/// The extension is normalized to zero when <see cref="Enabled"/> is <see langword="false"/>, so a
/// disabled policy always compares equal to <see cref="Disabled"/>.
/// </para>
/// </remarks>
public sealed record PartyVisibilityPolicy
{
    /// <summary>The largest party extension, in chunks.</summary>
    public const int MaxExtensionChunks = 64;

    /// <summary>Creates a party visibility rule.</summary>
    /// <param name="enabled">Whether party members may be visible beyond the base chunk square.</param>
    /// <param name="extensionChunks">
    /// Extra chunks beyond the base radius, measured as a Chebyshev distance. Negative values and
    /// values above <see cref="MaxExtensionChunks"/> are rejected.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="extensionChunks"/> is out of range.</exception>
    public PartyVisibilityPolicy(bool enabled, int extensionChunks = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(extensionChunks);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(extensionChunks, MaxExtensionChunks);

        Enabled = enabled;
        ExtensionChunks = enabled ? extensionChunks : 0;
    }

    /// <summary>A policy that never widens interest for party members.</summary>
    public static PartyVisibilityPolicy Disabled { get; } = new(false);

    /// <summary>The default policy: party members visible one chunk beyond the base square.</summary>
    public static PartyVisibilityPolicy Default { get; } = new(true, 1);

    /// <summary>Whether party members may be visible beyond the base chunk square.</summary>
    public bool Enabled { get; }

    /// <summary>The extra chunks beyond the base radius; zero when the policy is disabled.</summary>
    public int ExtensionChunks { get; }
}

/// <summary>
/// One observer's chunk area of interest and replication budget.
/// </summary>
/// <remarks>
/// <para>
/// The default area of interest is two chunks in every direction: a five by five chunk square. The
/// default party rule is enabled with a one-chunk extension, so the default visible set is the base
/// square plus party members in the ring from two to three chunks away.
/// </para>
/// <para>
/// The policy is immutable value data: two policies with the same values compare equal, so a changed
/// policy is detected without a revision counter. Chunk math only uses integer coordinates.
/// </para>
/// <para>
/// The alias capacity is deliberately not part of the policy. It is fixed when an observer is
/// registered and never resized, because resizing would silently change which aliases a client is
/// expected to hold; a policy change must not do that.
/// </para>
/// <para>
/// The bandwidth budget is the snapshot budget a healthy or slow observer may spend. ADR-075 targets
/// about 1,100 bytes of payload per unreliable snapshot so one snapshot fits one UDP packet; keyframes
/// travel reliably on the bulk lane, and the local player's own spawn is never deferred even when its
/// private sheet alone exceeds the target. The budget is a soft target owned by the replication layer;
/// interest management only carries it.
/// </para>
/// </remarks>
public sealed record InterestPolicy
{
    /// <summary>The default chunk radius: two chunks, a five by five area.</summary>
    public const int DefaultRadiusChunks = 2;

    /// <summary>The largest chunk radius a policy may declare.</summary>
    public const int MaxRadiusChunks = 64;

    /// <summary>
    /// The default snapshot budget of a healthy observer, in bytes. ADR-075 targets about 1,100 bytes
    /// so one snapshot fits one UDP packet.
    /// </summary>
    public const int DefaultMaxSnapshotBytes = 1100;

    /// <summary>The default snapshot budget of a slow observer, in bytes.</summary>
    public const int DefaultSlowClientBytes = 800;

    /// <summary>The default policy: radius two, default party rule, default budget.</summary>
    public static InterestPolicy Default { get; } = new();

    /// <summary>Creates an interest policy.</summary>
    /// <param name="radiusChunks">
    /// The Chebyshev radius of the area of interest, in chunks. Two yields a five by five square.
    /// </param>
    /// <param name="party">The party visibility rule; defaults to <see cref="PartyVisibilityPolicy.Default"/>.</param>
    /// <param name="budget">
    /// The snapshot budget; defaults to <see cref="DefaultMaxSnapshotBytes"/> and
    /// <see cref="DefaultSlowClientBytes"/>.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="radiusChunks"/> is negative or above <see cref="MaxRadiusChunks"/>, or a budget
    /// value is negative.
    /// </exception>
    public InterestPolicy(
        int radiusChunks = DefaultRadiusChunks,
        PartyVisibilityPolicy? party = null,
        SnapshotBandwidthPolicy? budget = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radiusChunks);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(radiusChunks, MaxRadiusChunks);

        var snapshotBudget = budget
            ?? new SnapshotBandwidthPolicy(DefaultMaxSnapshotBytes, DefaultSlowClientBytes);

        if (snapshotBudget.MaxSnapshotBytes < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(budget),
                snapshotBudget.MaxSnapshotBytes,
                "The snapshot budget cannot be negative.");
        }

        if (snapshotBudget.SlowClientBytes < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(budget),
                snapshotBudget.SlowClientBytes,
                "The slow-client budget cannot be negative.");
        }

        Party = party ?? PartyVisibilityPolicy.Default;
        RadiusChunks = radiusChunks;
        Budget = snapshotBudget;

        // Fail here, not on the first query, when the declared square cannot be represented.
        _ = VisibleChunkCount;
        _ = ExtendedChunkCount;
    }

    /// <summary>The Chebyshev radius of the area of interest, in chunks.</summary>
    public int RadiusChunks { get; }

    /// <summary>The party visibility rule applied beyond <see cref="RadiusChunks"/>.</summary>
    public PartyVisibilityPolicy Party { get; }

    /// <summary>The snapshot bandwidth budget carried for the replication layer.</summary>
    public SnapshotBandwidthPolicy Budget { get; }

    /// <summary>The number of chunks in the base area of interest.</summary>
    public int VisibleChunkCount =>
        checked(((RadiusChunks * 2) + 1) * ((RadiusChunks * 2) + 1));

    /// <summary>The extra chunks a party member may occupy beyond the base radius.</summary>
    public int PartyExtensionChunks => Party.Enabled ? Party.ExtensionChunks : 0;

    /// <summary>The number of chunks in the party extension ring; zero when party visibility is off.</summary>
    public int PartyRingCount =>
        PartyExtensionChunks == 0
            ? 0
            : checked(ExtendedChunkCount - VisibleChunkCount);

    /// <summary>The base radius plus the party extension, in chunks.</summary>
    public int ExtendedRadiusChunks => checked(RadiusChunks + PartyExtensionChunks);

    /// <summary>The number of chunks inside <see cref="ExtendedRadiusChunks"/>.</summary>
    public int ExtendedChunkCount =>
        checked(((ExtendedRadiusChunks * 2) + 1) * ((ExtendedRadiusChunks * 2) + 1));
}
