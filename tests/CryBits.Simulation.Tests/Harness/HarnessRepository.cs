namespace CryBits.Simulation.Tests.Harness;

/// <summary>Finds the checkout the tests were built from.</summary>
internal static class HarnessRepository
{
    /// <summary>Finds the repository root by walking up to the solution file.</summary>
    /// <returns>The absolute path of the repository root.</returns>
    /// <exception cref="InvalidOperationException">No solution file exists above the test output directory.</exception>
    internal static string Root()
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
            $"The repository root could not be found above the test output directory {AppContext.BaseDirectory}."
        );
    }
}
