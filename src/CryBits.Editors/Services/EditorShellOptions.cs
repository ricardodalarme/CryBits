namespace CryBits.Editors.Services;

/// <summary>
/// Shell-wide editor settings supplied by the composition root.
/// </summary>
/// <remarks>
/// <see cref="AuditIdentity"/> is displayed by the shell as the local author label. The content tooling
/// RPC carries no author field; the service records the authenticated caller on the revision it stores.
/// </remarks>
public sealed class EditorShellOptions
{
    /// <summary>The content tooling gRPC endpoint.</summary>
    public required string ServiceAddress { get; init; }

    /// <summary>The bearer token, or <see langword="null"/> when the endpoint is anonymous.</summary>
    public string? Token { get; init; }

    /// <summary>The local author label displayed by the shell.</summary>
    public required string AuditIdentity { get; init; }

    /// <summary>The revision the shell opens at startup, or <see cref="CryBits.Core.Ids.ContentRevision.Empty"/> for live.</summary>
    public CryBits.Core.Ids.ContentRevision InitialBaseRevision { get; init; }

    /// <summary>Whether the shell opens its initial workspace automatically.</summary>
    public bool AutoOpenWorkspace { get; init; }

    /// <summary>The quiet period before an edit-triggered validation pass starts.</summary>
    public TimeSpan ValidationDebounce { get; init; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Where the recent project list is kept, or <see langword="null"/> to keep none.</summary>
    public string? RecentProjectsFile { get; init; }

    /// <summary>The desktop default: the local tooling endpoint and the current operating-system user.</summary>
    public static EditorShellOptions Default { get; } = new()
    {
        ServiceAddress = "http://localhost:5180",
        RecentProjectsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CryBits", "recent-projects.txt"),
        AuditIdentity = string.IsNullOrWhiteSpace(Environment.UserName)
            ? "content-editor"
            : Environment.UserName,
    };
}
