namespace CryBits.Editors.Services;

/// <summary>
/// Shell-wide editor settings supplied by the composition root.
/// </summary>
/// <remarks>
/// The audit identity is shown in the shell and sent to the service as part of the authenticated
/// session; the editor never invents a per-revision author.
/// </remarks>
public sealed class EditorShellOptions
{
    /// <summary>The content tooling gRPC endpoint.</summary>
    public required string ServiceAddress { get; init; }

    /// <summary>The bearer token, or <see langword="null"/> when the endpoint is anonymous.</summary>
    public string? Token { get; init; }

    /// <summary>The audit identity displayed by the shell.</summary>
    public required string AuditIdentity { get; init; }

    /// <summary>The revision the shell opens at startup, or <see cref="CryBits.Core.Ids.ContentRevision.Empty"/> for live.</summary>
    public CryBits.Core.Ids.ContentRevision InitialBaseRevision { get; init; }

    /// <summary>Whether the shell opens its initial workspace automatically.</summary>
    public bool AutoOpenWorkspace { get; init; }

    /// <summary>The desktop default: the local tooling endpoint and the current operating-system user.</summary>
    public static EditorShellOptions Default { get; } = new()
    {
        ServiceAddress = "http://localhost:5180",
        AuditIdentity = string.IsNullOrWhiteSpace(Environment.UserName)
            ? "content-editor"
            : Environment.UserName,
    };
}
