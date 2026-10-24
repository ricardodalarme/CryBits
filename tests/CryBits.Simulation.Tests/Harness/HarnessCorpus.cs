using System.Text;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Locates the checked-in determinism corpus and the artifacts a determinism gate reads.
/// </summary>
/// <remarks>
/// The corpus lives in the source tree rather than in the test output, so a stale file is visible in review and a
/// replayed hash is compared against text that was actually checked in. The repository root is found by walking
/// up to the solution file, which works from the artifacts output directory on every operating system.
/// </remarks>
internal static class HarnessCorpus
{
    /// <summary>The directory of the corpus files, relative to the test project.</summary>
    internal const string DirectoryName = "Corpus";

    /// <summary>The checked-in three-hundred-tick corpus file.</summary>
    internal const string FileName = "harness-fixture-300.v1.corpus.txt";

    /// <summary>The switch that makes a missing corpus a hard failure instead of a skip.</summary>
    internal const string RequiredVariable = "CRYBITS_REQUIRE_DETERMINISM";

    /// <summary>The switch that rewrites the corpus from the current fixture scenario.</summary>
    internal const string RegenerateVariable = "CRYBITS_REGENERATE_CORPUS";

    /// <summary>The fingerprint artifact a CI job prints.</summary>
    internal const string FingerprintArtifact = "fingerprint.txt";

    /// <summary>Gets a value indicating whether the current process must not skip determinism coverage.</summary>
    internal static bool Required =>
        string.Equals(Environment.GetEnvironmentVariable(RequiredVariable), "1", StringComparison.Ordinal);

    /// <summary>Gets a value indicating whether the corpus should be rewritten before it is read.</summary>
    internal static bool RegenerateRequested =>
        string.Equals(Environment.GetEnvironmentVariable(RegenerateVariable), "1", StringComparison.Ordinal);

    /// <summary>Gets the absolute path of the checked-in corpus file.</summary>
    /// <returns>The corpus file path.</returns>
    internal static string FilePath() => Path.Combine(DirectoryPath(), FileName);

    /// <summary>Gets the absolute path of the corpus directory.</summary>
    /// <returns>The corpus directory path.</returns>
    internal static string DirectoryPath() =>
        Path.Combine(RepositoryRoot(), "tests", "CryBits.Simulation.Tests", "Harness", DirectoryName);

    /// <summary>Reads a canonical text file with its line endings normalized to <c>LF</c>.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The normalized text of the file.</returns>
    internal static string ReadCanonicalText(string path) =>
        File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>Writes the produced fingerprint where the CI gate prints it.</summary>
    /// <param name="fingerprint">The lowercase hexadecimal fingerprint of the live run.</param>
    internal static void EmitFingerprint(string fingerprint)
    {
        var directory = Path.Combine(RepositoryRoot(), "artifacts", "determinism");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, FingerprintArtifact), fingerprint + "\n");
    }

    /// <summary>Finds the repository root by walking up to the solution file.</summary>
    /// <returns>The absolute path of the repository root.</returns>
    /// <exception cref="InvalidOperationException">No solution file exists above the test output directory.</exception>
    internal static string RepositoryRoot()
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
