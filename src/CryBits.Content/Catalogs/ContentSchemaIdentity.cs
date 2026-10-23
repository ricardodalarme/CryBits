using CryBits.Core.Hashing;
using System.Globalization;

namespace CryBits.Content.Catalogs;

/// <summary>
/// Derives the stable identity of a content schema version.
/// </summary>
/// <remarks>
/// <para>
/// The identity is text-derived rather than random so every compiler build and every content store
/// agrees on the identity of one schema version. It is the single source of truth for the
/// <c>crybits.content.schema.{version}</c> formula: the compiler emits it and tooling verifies it
/// through this helper instead of duplicating the literal.
/// </para>
/// <para>
/// A schema change is therefore a deliberate change to the version value, and a bundle compiled
/// against one schema version cannot be mistaken for a bundle compiled against another.
/// </para>
/// </remarks>
public static class ContentSchemaIdentity
{
    /// <summary>The stable prefix of every schema identity.</summary>
    public const string Prefix = "crybits.content.schema.";

    /// <summary>Computes the identity of a content schema version.</summary>
    /// <param name="schemaVersion">The schema version.</param>
    /// <returns>The stable schema hash.</returns>
    public static ContentHash Compute(ContentSchemaVersion schemaVersion) =>
        ContentHash.FromUtf8(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{Prefix}{schemaVersion.Value}"));
}
