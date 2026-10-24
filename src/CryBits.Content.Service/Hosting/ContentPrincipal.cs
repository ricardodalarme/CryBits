using CryBits.Content.Service.Contracts;

namespace CryBits.Content.Service.Hosting;

/// <summary>
/// The authenticated caller of a content-service RPC.
/// </summary>
/// <remarks>
/// The principal is resolved once per call from the bearer token and stored in the gRPC user state.
/// Handlers never read a role from a request body.
/// </remarks>
/// <param name="Actor">The stable actor name associated with the token.</param>
/// <param name="Roles">The roles granted to the token.</param>
public sealed record ContentPrincipal(string Actor, IReadOnlySet<string> Roles)
{
    /// <summary>Returns whether the principal holds a role.</summary>
    /// <param name="role">The role name.</param>
    /// <returns><see langword="true"/> when the role is granted.</returns>
    public bool HasRole(string role) => Roles.Contains(role);

    /// <summary>Returns whether the principal may edit drafts and assets.</summary>
    public bool CanEdit => HasRole(ContentRoles.Editor) || HasRole(ContentRoles.Admin);

    /// <summary>Returns whether the principal may publish a draft.</summary>
    public bool CanPublish => CanEdit || HasRole(ContentRoles.Publisher);

    /// <summary>Returns whether the principal may promote or roll back a revision.</summary>
    public bool CanPromote => HasRole(ContentRoles.Publisher) || HasRole(ContentRoles.Admin);

    /// <summary>A principal with no roles, used only when auth is explicitly disabled.</summary>
    public static ContentPrincipal Anonymous { get; } =
        new("anonymous", new HashSet<string>(StringComparer.Ordinal));
}

/// <summary>
/// Resolves bearer tokens to content-service principals.
/// </summary>
/// <remarks>
/// The directory is configured by the host. The service stores no token in logs or audit rows and
/// fails closed when a token is unknown.
/// </remarks>
public interface IContentTokenDirectory
{
    /// <summary>Resolves a raw token.</summary>
    /// <param name="token">The bearer token from the authorization metadata.</param>
    /// <returns>The principal, or <see langword="null"/> when the token is unknown.</returns>
    ContentPrincipal? Resolve(string token);
}
