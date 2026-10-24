using CryBits.Content.Service.Contracts;

namespace CryBits.Content.Service.Hosting;

/// <summary>
/// Host configuration of the content service.
/// </summary>
/// <remarks>
/// The store root is a dedicated content-addressed directory, separate from the game server and the
/// database. Tokens are configured by the host; no token is baked into the binary.
/// </remarks>
public sealed class ContentServiceOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "ContentService";

    /// <summary>The filesystem root of the content-addressed store.</summary>
    public string StoreRoot { get; set; } = "content-store";

    /// <summary>The maximum accepted source-asset upload in bytes.</summary>
    public int MaxAssetBytes { get; set; } = 64 * 1024 * 1024;

    /// <summary>The number of recent revisions retention keeps in addition to the live chain.</summary>
    public int RetentionRecentCount { get; set; } = 10;

    /// <summary>Configures whether the service accepts unauthenticated tooling calls.</summary>
    /// <remarks>
    /// This exists only for local single-user tooling. It must remain <see langword="false"/> for a
    /// shared or production deployment.
    /// </remarks>
    public bool AllowAnonymous { get; set; }

    /// <summary>The configured bearer tokens and their roles.</summary>
    public Dictionary<string, ContentTokenOptions> Tokens { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>One configured content-service token.</summary>
public sealed class ContentTokenOptions
{
    /// <summary>The actor name recorded in audit rows.</summary>
    public string Actor { get; set; } = "unknown";

    /// <summary>The roles granted to the token.</summary>
    public string[] Roles { get; set; } = [];
}

/// <summary>
/// Resolves tokens from host configuration.
/// </summary>
/// <remarks>
/// The comparison is ordinal and exact. Tokens are never logged.
/// </remarks>
public sealed class ConfiguredContentTokenDirectory : IContentTokenDirectory
{
    private readonly Dictionary<string, ContentPrincipal> _principals;

    /// <summary>Creates the directory from options.</summary>
    /// <param name="options">The host options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ConfiguredContentTokenDirectory(ContentServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _principals = new Dictionary<string, ContentPrincipal>(StringComparer.Ordinal);
        foreach (var pair in options.Tokens)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
            {
                continue;
            }

            _principals[pair.Key] = new ContentPrincipal(
                pair.Value.Actor,
                new HashSet<string>(pair.Value.Roles, StringComparer.Ordinal));
        }
    }

    /// <summary>The number of configured tokens.</summary>
    public int Count => _principals.Count;

    /// <inheritdoc />
    public ContentPrincipal? Resolve(string token) =>
        _principals.TryGetValue(token, out var principal) ? principal : null;
}
