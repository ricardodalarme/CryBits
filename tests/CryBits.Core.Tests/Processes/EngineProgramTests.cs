using CryBits.Core.Processes;

namespace CryBits.Core.Tests.Processes;

/// <summary>Verifies how another engine program is started.</summary>
public sealed class EngineProgramTests
{
    [Fact]
    public void A_source_build_runs_through_dotnet()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-program-").FullName;
        try
        {
            var assembly = Path.Combine(folder, "Program.dll");

            var (file, arguments) = EngineProgram.Command(assembly);

            Assert.Equal("dotnet", file);
            Assert.Equal([assembly], arguments);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_download_runs_its_own_executable()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-program-").FullName;
        try
        {
            var executable = Path.Combine(folder, OperatingSystem.IsWindows() ? "Program.exe" : "Program");
            File.WriteAllText(executable, string.Empty);
            File.WriteAllText(Path.Combine(folder, "System.Private.CoreLib.dll"), string.Empty);

            var (file, arguments) = EngineProgram.Command(Path.Combine(folder, "Program.dll"));

            Assert.Equal(executable, file);
            Assert.Empty(arguments);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_downloaded_server_is_not_named_like_a_mac_application()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-program-").FullName;
        try
        {
            var executable = Path.Combine(
                folder,
                OperatingSystem.IsWindows() ? "CryBits.Server.exe" : "CryBits.Server"
            );
            File.WriteAllText(executable, string.Empty);
            File.WriteAllText(Path.Combine(folder, "System.Private.CoreLib.dll"), string.Empty);

            var (file, _) = EngineProgram.Command(Path.Combine(folder, "CryBits.Server.App.dll"));

            Assert.Equal(executable, file);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
