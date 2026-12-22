namespace CryBits.Editors.Services;

/// <summary>Editor settings supplied by the composition root.</summary>
public sealed class EditorShellOptions
{
    /// <summary>The quiet period before an edit-triggered validation pass starts.</summary>
    public TimeSpan ValidationDebounce { get; init; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Where the recent project list is kept, or <see langword="null"/> to keep none.</summary>
    public string? RecentProjectsFile { get; init; }

    /// <summary>The desktop default.</summary>
    public static EditorShellOptions Default { get; } = new()
    {
        RecentProjectsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CryBits", "recent-projects.txt"),
    };
}
