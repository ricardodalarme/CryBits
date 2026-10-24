namespace CryBits.Content.Service.Contracts;

/// <summary>
/// The stable error codes of the content service.
/// </summary>
/// <remarks>
/// The codes are part of the tooling contract: clients switch on them, and the service maps them to
/// gRPC status codes and to the <c>content-error-code</c> trailer. They are never renumbered or
/// reworded into a different meaning.
/// </remarks>
public static class ContentServiceErrorCodes
{
    /// <summary>The requested workspace, revision, report, or asset does not exist.</summary>
    public const string NotFound = "not_found";

    /// <summary>The request conflicts with current state, for example a stale draft base.</summary>
    public const string Conflict = "conflict";

    /// <summary>The draft or bundle has validation errors.</summary>
    public const string ValidationFailed = "validation_failed";

    /// <summary>The caller is unauthenticated or lacks the required role.</summary>
    public const string Unauthorized = "unauthorized";

    /// <summary>Uploaded bytes do not match their claimed SHA-256 identity.</summary>
    public const string HashMismatch = "hash_mismatch";

    /// <summary>The service or its database or store is not available.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>The request is malformed for a reason other than a conflict.</summary>
    public const string InvalidArgument = "invalid_argument";
}

/// <summary>
/// The role names accepted by the content service.
/// </summary>
/// <remarks>
/// Roles travel inside the bearer token; the service resolves them and never trusts a role claimed by
/// a request body.
/// </remarks>
public static class ContentRoles
{
    /// <summary>Opens, edits, and validates drafts, and uploads assets.</summary>
    public const string Editor = "ContentEditor";

    /// <summary>Publishes, promotes, and rolls back revisions.</summary>
    public const string Publisher = "ContentPublisher";

    /// <summary>Administers retention and any operation a publisher can perform.</summary>
    public const string Admin = "ContentAdmin";
}

/// <summary>
/// The gRPC metadata keys and formats used for content-service authentication.
/// </summary>
public static class ContentAuthMetadata
{
    /// <summary>The request metadata key that carries the bearer token.</summary>
    public const string AuthorizationKey = "authorization";

    /// <summary>The trailer key that carries the stable content error code.</summary>
    public const string ErrorCodeKey = "content-error-code";

    /// <summary>The authorization scheme prefix.</summary>
    public const string BearerPrefix = "Bearer ";

    /// <summary>Formats a bearer metadata value.</summary>
    /// <param name="token">The raw token. It must not be blank.</param>
    /// <returns>The <c>Bearer &lt;token&gt;</c> value.</returns>
    /// <exception cref="ArgumentException"><paramref name="token"/> is blank.</exception>
    public static string Bearer(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return BearerPrefix + token;
    }

    /// <summary>Extracts the raw token from an authorization metadata value.</summary>
    /// <param name="value">The metadata value.</param>
    /// <param name="token">The raw token when the value is a bearer credential.</param>
    /// <returns><see langword="true"/> when the value carries a bearer token.</returns>
    public static bool TryReadBearer(string? value, out string token)
    {
        token = string.Empty;
        if (value is null || !value.StartsWith(BearerPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var candidate = value[BearerPrefix.Length..].Trim();
        if (candidate.Length == 0)
        {
            return false;
        }

        token = candidate;
        return true;
    }
}
