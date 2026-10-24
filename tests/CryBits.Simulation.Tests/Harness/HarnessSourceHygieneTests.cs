namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Guards the harness path against the ambient state a deterministic run must never consume.
/// </summary>
/// <remarks>
/// <para>
/// The harness is the reference runner of the determinism contract, so a wall-clock read, a process-wide
/// random source, or a random identity inside it would defeat every replay at once. The check reads the harness
/// sources of the checkout and fails on a forbidden API, which keeps a future edit from reintroducing one
/// silently.
/// </para>
/// <para>
/// The second check guards the narrower path that turns simulation state into canonical text and hashes. That
/// path must be a pure function of its input, so it may not iterate a hash-ordered collection: a
/// <c>Dictionary</c> or <c>HashSet</c> enumeration order is an implementation detail of the runtime and would
/// make the corpus depend on the process that produced it.
/// </para>
/// </remarks>
public sealed class HarnessSourceHygieneTests
{
    private static readonly string[] ForbiddenTokens =
    [
        "DateTime.",
        "DateTimeOffset.",
        "Random.Shared",
        "new Random(",
        "System.Random",
        "Guid.NewGuid",
        "Environment.TickCount",
        "Environment.ProcessId",
        "Stopwatch",
        "TimeProvider",
        "Task.Delay",
        "HashCode.Combine",
    ];

    private static readonly string[] UnorderedCollectionTokens =
    [
        "Dictionary<",
        "HashSet<",
        "ImmutableDictionary<",
        "ImmutableHashSet<",
        "ConcurrentDictionary<",
        "ToDictionary(",
        "ToHashSet(",
        ".Keys",
        ".Values",
    ];

    /// <summary>The harness sources never read the wall clock or process-wide randomness.</summary>
    [Fact]
    public void Harness_sources_do_not_read_the_wall_clock_or_process_randomness()
    {
        foreach (var file in SourceFiles(Path.Combine("src", "CryBits.Simulation.Harness")))
        {
            var text = File.ReadAllText(file);

            foreach (var token in ForbiddenTokens)
            {
                Assert.False(
                    text.Contains(token, StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} uses the forbidden deterministic-harness token '{token}'.");
            }
        }
    }

    /// <summary>The hashing and replay sources never iterate an unordered collection into their output.</summary>
    [Fact]
    public void Hashing_and_replay_sources_do_not_iterate_unordered_collections()
    {
        var files = SourceFiles(Path.Combine("src", "CryBits.Simulation.Harness", "Hashing"))
            .Concat(SourceFiles(Path.Combine("src", "CryBits.Simulation.Harness", "Replay")))
            .ToArray();

        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);

            foreach (var token in UnorderedCollectionTokens)
            {
                Assert.False(
                    text.Contains(token, StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} uses the order-unstable token '{token}' on the canonical output path.");
            }
        }
    }

    /// <summary>Enumerates the C# files under a repository-relative directory.</summary>
    /// <param name="relativeDirectory">The directory, relative to the repository root.</param>
    /// <returns>The absolute paths of the source files.</returns>
    private static string[] SourceFiles(string relativeDirectory)
    {
        var directory = Path.Combine(HarnessCorpus.RepositoryRoot(), relativeDirectory);
        Assert.True(Directory.Exists(directory), $"The source directory was not found at {directory}.");

        return [.. Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
    }
}
