namespace CryBits.Editor.Services.Play;

/// <summary>Settings for the Play button: where the engine programs are and how the test game starts.</summary>
public sealed class EditorPlayOptions
{
    /// <summary>The checkout that holds <c>CryBits.slnx</c>, or <see langword="null"/> to find it.</summary>
    public string? RepositoryRoot { get; init; }

    /// <summary>The server project under <c>src</c>.</summary>
    public string ServerProject { get; init; } = "CryBits.Server.App";

    /// <summary>The client project under <c>src</c>.</summary>
    public string ClientProject { get; init; } = "CryBits.Client.Desktop";

    /// <summary>The built server program, or <see langword="null"/> to build and locate it.</summary>
    public string? ServerProgram { get; init; }

    /// <summary>The built client program, or <see langword="null"/> to build and locate it.</summary>
    public string? ClientProgram { get; init; }

    /// <summary>Where a download keeps the server and client, beside the editor.</summary>
    public string ProgramDirectory { get; init; } = AppContext.BaseDirectory;

    /// <summary>The <c>dotnet</c> program used to build and run the engine programs.</summary>
    public string DotnetExecutable { get; init; } = "dotnet";

    /// <summary>Whether the server and client projects are built before they start.</summary>
    public bool BuildPrograms { get; init; } = true;

    /// <summary>How long the server has to report that it started.</summary>
    public TimeSpan ServerStartTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How long the setup client has to create the test account and character.</summary>
    public TimeSpan ClientSetupTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The account the test character belongs to.</summary>
    public string TestAccount { get; init; } = "editor_test";

    /// <summary>The password of the test account.</summary>
    public string TestPassword { get; init; } = "editor-password-1";

    /// <summary>The name of the test character.</summary>
    public string TestCharacter { get; init; } = "EditorHero";

    /// <summary>Chooses the server port, or <see langword="null"/> to bind a free local UDP port.</summary>
    public Func<int>? AllocatePort { get; init; }

    /// <summary>Chooses the sign-in port, or <see langword="null"/> to bind a free local TCP port.</summary>
    public Func<int>? AllocateLoginPort { get; init; }
}

/// <summary>Finds the engine checkout for the editor's Play button.</summary>
public static class PlayPaths
{
    /// <summary>Finds the folder that holds <c>CryBits.slnx</c>.</summary>
    /// <param name="configured">An explicit root, or <see langword="null"/>.</param>
    /// <returns>The absolute folder path.</returns>
    /// <exception cref="InvalidOperationException">No folder above the search starts holds <c>CryBits.slnx</c>.</exception>
    public static string FindRepositoryRoot(string? configured = null)
    {
        string?[] starts =
        [
            configured,
            Environment.GetEnvironmentVariable("CRYBITS_ROOT"),
            Environment.CurrentDirectory,
            AppContext.BaseDirectory,
        ];
        foreach (var start in starts)
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            for (DirectoryInfo? folder = new(start); folder is not null; folder = folder.Parent)
            {
                if (File.Exists(Path.Combine(folder.FullName, "CryBits.slnx")))
                {
                    return folder.FullName;
                }
            }
        }

        throw new InvalidOperationException("Run the editor inside a CryBits checkout or set CRYBITS_ROOT.");
    }
}
