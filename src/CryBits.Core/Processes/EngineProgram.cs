namespace CryBits.Core.Processes;

/// <summary>How to start another engine program, from a source build or from a download.</summary>
public static class EngineProgram
{
    /// <summary>Chooses what to run for a built program assembly.</summary>
    /// <param name="assembly">The path of the program's <c>.dll</c>.</param>
    /// <param name="dotnet">The <c>dotnet</c> program, for a build that needs an installed .NET.</param>
    /// <returns>The file to run, and the arguments that go before the program's own.</returns>
    /// <remarks>
    /// A download brings .NET with it, beside the program, and has no <c>dotnet</c> to call: its own
    /// executable is run.
    /// </remarks>
    public static (string FileName, IReadOnlyList<string> Arguments) Command(string assembly, string dotnet = "dotnet")
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var folder = Path.GetDirectoryName(assembly) ?? string.Empty;
        var executable = Path.Combine(folder, ExecutableName(Path.GetFileNameWithoutExtension(assembly)));
        var bringsDotnet = File.Exists(Path.Combine(folder, "System.Private.CoreLib.dll"));
        return bringsDotnet && File.Exists(executable) ? (executable, []) : (dotnet, [assembly]);
    }

    // macOS kills a plain program named "*.App", which it takes for an application folder.
    private static string ExecutableName(string assembly)
    {
        var name = assembly.EndsWith(".App", StringComparison.Ordinal) ? assembly[..^".App".Length] : assembly;
        return OperatingSystem.IsWindows() ? name + ".exe" : name;
    }
}
