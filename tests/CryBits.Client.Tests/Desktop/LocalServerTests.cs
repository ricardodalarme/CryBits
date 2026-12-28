using CryBits.Client.Desktop.SinglePlayer;

namespace CryBits.Client.Tests.Desktop;

/// <summary>Single-player server discovery and graceful shutdown budget.</summary>
public sealed class LocalServerTests
{
    [Fact]
    public void Shutdown_wait_exceeds_the_server_shutdown_budget()
    {
        Assert.True(LocalServer.ShutdownWait > TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void ResolveProgram_finds_release_and_debug_artifacts_under_solution_root_and_ignores_unrelated_parents()
    {
        var root = Directory.CreateTempSubdirectory("crybits-local-server-").FullName;
        try
        {
            // A stray assembly in a parent directory without CryBits.slnx must never be picked.
            var parentStray = Path.Combine(root, "CryBits.Server.App.dll");
            File.WriteAllText(parentStray, string.Empty);

            var isolated = Path.Combine(root, "isolated", "bin");
            Directory.CreateDirectory(isolated);
            Assert.Throws<InvalidOperationException>(() =>
                LocalServer.ResolveProgram(null, isolated, isolated, environmentProgram: null, preferRelease: true)
            );

            // Beside the client executable is always checked directly.
            var beside = Path.Combine(isolated, "CryBits.Server.App.dll");
            File.WriteAllText(beside, string.Empty);
            Assert.Equal(
                Path.GetFullPath(beside),
                LocalServer.ResolveProgram(null, isolated, isolated, environmentProgram: null, preferRelease: true)
            );

            // Under a repository root containing CryBits.slnx, both release and debug artifacts are discovered.
            var repo = Path.Combine(root, "repo");
            var working = Path.Combine(repo, "samples", "StarterGame");
            var clientBase = Path.Combine(repo, "artifacts", "bin", "CryBits.Client.Desktop", "release");
            var releaseDll = Path.Combine(
                repo,
                "artifacts",
                "bin",
                "CryBits.Server.App",
                "release",
                "CryBits.Server.App.dll"
            );
            var debugDll = Path.Combine(
                repo,
                "artifacts",
                "bin",
                "CryBits.Server.App",
                "debug",
                "CryBits.Server.App.dll"
            );
            Directory.CreateDirectory(working);
            Directory.CreateDirectory(clientBase);
            Directory.CreateDirectory(Path.GetDirectoryName(releaseDll)!);
            File.WriteAllText(Path.Combine(repo, "CryBits.slnx"), string.Empty);
            File.WriteAllText(releaseDll, string.Empty);

            Assert.Equal(
                Path.GetFullPath(releaseDll),
                LocalServer.ResolveProgram(null, clientBase, working, environmentProgram: null, preferRelease: false)
            );
            Assert.Equal(
                Path.GetFullPath(releaseDll),
                LocalServer.ResolveProgram(null, clientBase, working, environmentProgram: null, preferRelease: true)
            );

            Directory.CreateDirectory(Path.GetDirectoryName(debugDll)!);
            File.WriteAllText(debugDll, string.Empty);

            Assert.Equal(
                Path.GetFullPath(debugDll),
                LocalServer.ResolveProgram(null, clientBase, working, environmentProgram: null, preferRelease: false)
            );
            Assert.Equal(
                Path.GetFullPath(releaseDll),
                LocalServer.ResolveProgram(null, clientBase, working, environmentProgram: null, preferRelease: true)
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
