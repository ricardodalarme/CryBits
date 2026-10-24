namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Guards the harness path against the ambient state a deterministic run must never consume.
/// </summary>
/// <remarks>
/// The harness is the reference runner of the determinism contract, so a wall-clock read, a process-wide
/// random source, or a random identity inside it would defeat every replay at once. The check reads the harness
/// sources of the checkout and fails on a forbidden API, which keeps a future edit from reintroducing one
/// silently.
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
        "Stopwatch",
        "TimeProvider",
        "Task.Delay",
    ];

    /// <summary>The harness sources never read the wall clock or process-wide randomness.</summary>
    [Fact]
    public void Harness_sources_do_not_read_the_wall_clock_or_process_randomness()
    {
        var directory = Path.Combine(FindRepositoryRoot(), "src", "CryBits.Simulation.Harness");
        Assert.True(Directory.Exists(directory), $"The harness source directory was not found at {directory}.");

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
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

    /// <summary>Finds the repository root by walking up to the solution file.</summary>
    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            $"The repository root could not be found above the test output directory {AppContext.BaseDirectory}.");
    }
}
