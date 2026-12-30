namespace CryBits.Editor.Workspace;

/// <summary>Editor settings supplied by the composition root.</summary>
public sealed class EditorShellOptions
{
    /// <summary>The quiet period before an edit-triggered validation pass starts.</summary>
    public TimeSpan ValidationDebounce { get; init; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Where the recent project list is kept, or <see langword="null"/> to keep none.</summary>
    public string? RecentProjectsFile { get; init; }

    /// <summary>Where preferences such as the theme are kept, or <see langword="null"/> to keep none.</summary>
    public string? PreferencesFile { get; init; }

    /// <summary>How the Play button finds and starts the game's server and client.</summary>
    public EditorPlayOptions? Play { get; init; }

    /// <summary>The desktop default.</summary>
    public static EditorShellOptions Default { get; } =
        new()
        {
            RecentProjectsFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CryBits",
                "recent-projects.txt"
            ),
            PreferencesFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CryBits",
                "editor-preferences.json"
            ),
        };
}
