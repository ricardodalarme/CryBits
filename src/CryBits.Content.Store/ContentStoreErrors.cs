using CryBits.Core.Results;

namespace CryBits.Content.Store;

/// <summary>
/// The stable failure codes of the content store.
/// </summary>
/// <remarks>
/// The values are part of the tooling contract and are mapped to gRPC status details by the content
/// service. They must never be renumbered.
/// </remarks>
public static class ContentStoreErrors
{
    /// <summary>The requested artifact does not exist.</summary>
    public const string NotFound = "content.store.not_found";

    /// <summary>The artifact already exists with different bytes.</summary>
    public const string Conflict = "content.store.conflict";

    /// <summary>The bundle bytes are not a valid bundle, or do not describe the claimed revision.</summary>
    public const string InvalidBundle = "content.store.invalid_bundle";

    /// <summary>The bundle was compiled against a schema this build does not support.</summary>
    public const string SchemaMismatch = "content.store.schema_mismatch";

    /// <summary>The asset bytes do not hash to the claimed identity.</summary>
    public const string HashMismatch = "content.store.hash_mismatch";

    /// <summary>The store root cannot be read or written.</summary>
    public const string Unavailable = "content.store.unavailable";

    /// <summary>The retention request is invalid.</summary>
    public const string InvalidArgument = "content.store.invalid_argument";

    /// <summary>Creates a not-found error.</summary>
    /// <param name="message">The human-readable description.</param>
    /// <returns>The stable error.</returns>
    public static Error Missing(string message) => new(NotFound, message);

    /// <summary>Creates a conflict error.</summary>
    /// <param name="message">The human-readable description.</param>
    /// <returns>The stable error.</returns>
    public static Error ConflictError(string message) => new(Conflict, message);

    /// <summary>Creates an invalid-bundle error.</summary>
    /// <param name="message">The human-readable description.</param>
    /// <returns>The stable error.</returns>
    public static Error Invalid(string message) => new(InvalidBundle, message);

    /// <summary>Creates a schema-mismatch error.</summary>
    /// <param name="message">The human-readable description.</param>
    /// <returns>The stable error.</returns>
    public static Error Schema(string message) => new(SchemaMismatch, message);

    /// <summary>Creates a hash-mismatch error.</summary>
    /// <param name="message">The human-readable description.</param>
    /// <returns>The stable error.</returns>
    public static Error Hash(string message) => new(HashMismatch, message);

    /// <summary>Creates an unavailable error.</summary>
    /// <param name="message">The human-readable description.</param>
    /// <returns>The stable error.</returns>
    public static Error Unreachable(string message) => new(Unavailable, message);

    /// <summary>Creates an invalid-argument error.</summary>
    /// <param name="message">The human-readable description.</param>
    /// <returns>The stable error.</returns>
    public static Error InvalidArgumentError(string message) => new(InvalidArgument, message);
}
