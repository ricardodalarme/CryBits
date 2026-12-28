using System.Diagnostics;

namespace CryBits.Cli.Mcp;

/// <summary>The engine checkout the tools build and run.</summary>
/// <param name="Root">The folder that holds <c>CryBits.slnx</c>.</param>
public sealed record Repository(string Root)
{
    /// <summary>Finds the checkout from <c>CRYBITS_ROOT</c>, the working directory or the program's folder.</summary>
    /// <returns>The root folder.</returns>
    /// <exception cref="InvalidOperationException">No folder above holds <c>CryBits.slnx</c>.</exception>
    public static string Find()
    {
        foreach (
            var start in new[]
            {
                Environment.GetEnvironmentVariable("CRYBITS_ROOT"),
                Environment.CurrentDirectory,
                AppContext.BaseDirectory,
            }
        )
        {
            for (
                var folder = start is null ? null : new DirectoryInfo(start);
                folder is not null;
                folder = folder.Parent
            )
            {
                if (File.Exists(Path.Combine(folder.FullName, "CryBits.slnx")))
                {
                    return folder.FullName;
                }
            }
        }

        throw new InvalidOperationException("Run the tools inside a CryBits checkout or set CRYBITS_ROOT.");
    }

    /// <summary>Builds one project and returns the path of its program.</summary>
    /// <param name="project">The project name under <c>src</c>.</param>
    /// <param name="cancellationToken">Cancels the build.</param>
    /// <returns>The built assembly.</returns>
    public Task<string> BuildAsync(string project, CancellationToken cancellationToken) =>
        BuildProjectAsync(
            Path.Combine(Root, "src", project, project + ".csproj"),
            Path.Combine(Root, "artifacts"),
            cancellationToken
        );

    /// <summary>Builds a project of this checkout, wherever it is, and returns the path of its assembly.</summary>
    /// <param name="path">The project file.</param>
    /// <param name="artifacts">The folder the build writes into.</param>
    /// <param name="cancellationToken">Cancels the build.</param>
    /// <returns>The built assembly.</returns>
    public async Task<string> BuildProjectAsync(string path, string artifacts, CancellationToken cancellationToken)
    {
        var project = Path.GetFileNameWithoutExtension(path);
        // Two agents can start programs in the same checkout at once; one build at a time keeps their
        // shared output folders intact.
        var lockFolder = Path.Combine(Root, "artifacts", ".build");
        Directory.CreateDirectory(lockFolder);
        FileStream buildLock;
        while (true)
        {
            try
            {
                buildLock = new FileStream(
                    Path.Combine(lockFolder, "programs.lock"),
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
                break;
            }
            catch (IOException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }

        using (buildLock)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = Root,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var argument in new[] { "build", path, "--artifacts-path", artifacts, "--nologo", "-v", "q" })
            {
                start.ArgumentList.Add(argument);
            }

            using var build = Process.Start(start)!;
            var output = build.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = build.StandardError.ReadToEndAsync(cancellationToken);
            await build.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (build.ExitCode != 0)
            {
                var errors = (await output + await error)
                    .Split('\n')
                    .Where(static line => line.Contains("error", StringComparison.Ordinal))
                    .Take(10);
                throw new InvalidOperationException($"{project} does not build:\n{string.Join('\n', errors)}");
            }

            return Path.Combine(artifacts, "bin", project, "debug", project + ".dll");
        }
    }
}
