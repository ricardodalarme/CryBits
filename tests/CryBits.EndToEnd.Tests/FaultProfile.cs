namespace CryBits.EndToEnd.Tests;

/// <summary>
/// One seeded bad-network condition for the end-to-end slice matrix.
/// </summary>
/// <param name="Name">The stable condition name used by the test case.</param>
/// <param name="Seed">The fixed seed for loss, duplication, reorder and jitter draws.</param>
/// <param name="LossPermille">How often a datagram is dropped, in permille.</param>
/// <param name="DuplicationPermille">How often a datagram is sent twice, in permille.</param>
/// <param name="ReorderPermille">How often a datagram receives an extra reorder delay, in permille.</param>
/// <param name="Delay">The base one-way delay.</param>
/// <param name="Jitter">The uniform jitter upper bound added to the base delay.</param>
/// <param name="ReorderDelay">The base extra delay of a reordered datagram; multiplied by one to four.</param>
/// <param name="DuplicateDelay">The extra delay of the repeated copy of a duplicated datagram.</param>
internal sealed record FaultProfile(
    string Name,
    ulong Seed,
    int LossPermille = 0,
    int DuplicationPermille = 0,
    int ReorderPermille = 0,
    TimeSpan Delay = default,
    TimeSpan Jitter = default,
    TimeSpan ReorderDelay = default,
    TimeSpan DuplicateDelay = default
)
{
    private static readonly TimeSpan DefaultReorderDelay = TimeSpan.FromMilliseconds(12);
    private static readonly TimeSpan DefaultDuplicateDelay = TimeSpan.FromMilliseconds(5);

    /// <summary>The matrix the slice test runs through in CI.</summary>
    public static IReadOnlyList<FaultProfile> Matrix { get; } =
    [
        new("clean", 0xE05_0700_0001UL),
        new(
            "loss",
            0xE05_0700_0002UL,
            LossPermille: 25,
            Delay: TimeSpan.FromMilliseconds(10),
            Jitter: TimeSpan.FromMilliseconds(5)
        ),
        new(
            "duplicate",
            0xE05_0700_0003UL,
            DuplicationPermille: 200,
            Delay: TimeSpan.FromMilliseconds(5),
            DuplicateDelay: DefaultDuplicateDelay
        ),
        new(
            "reorder",
            0xE05_0700_0004UL,
            ReorderPermille: 300,
            Delay: TimeSpan.FromMilliseconds(5),
            ReorderDelay: DefaultReorderDelay
        ),
        new(
            "combined",
            0xE05_0700_0005UL,
            LossPermille: 25,
            DuplicationPermille: 150,
            ReorderPermille: 300,
            Delay: TimeSpan.FromMilliseconds(10),
            Jitter: TimeSpan.FromMilliseconds(5),
            ReorderDelay: DefaultReorderDelay,
            DuplicateDelay: DefaultDuplicateDelay
        ),
    ];

    /// <summary>Returns whether the profile injects any condition at all.</summary>
    public bool HasFaults =>
        LossPermille > 0
        || DuplicationPermille > 0
        || ReorderPermille > 0
        || Delay > TimeSpan.Zero
        || Jitter > TimeSpan.Zero;

    /// <summary>Finds a matrix profile by its condition name.</summary>
    /// <param name="name">The condition name; case-insensitive.</param>
    /// <returns>The matching profile.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a matrix condition.</exception>
    public static FaultProfile ByName(string name)
    {
        foreach (var profile in Matrix)
        {
            if (string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return profile;
            }
        }

        throw new ArgumentException("Unknown fault matrix condition '" + name + "'.", nameof(name));
    }

    /// <summary>Returns a readable description that includes the seed.</summary>
    /// <returns>The condition name, seed and settings.</returns>
    public override string ToString() =>
        $"{Name} seed=0x{Seed:X16} loss={LossPermille}permille duplicate={DuplicationPermille}permille "
        + $"reorder={ReorderPermille}permille delay={Delay.TotalMilliseconds}ms jitter={Jitter.TotalMilliseconds}ms";
}
