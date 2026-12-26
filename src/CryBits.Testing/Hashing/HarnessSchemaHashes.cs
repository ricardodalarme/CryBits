using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;
using CryBits.Gameplay.Shared.Registration;
using System.Text;

namespace CryBits.Testing.Hashing;

/// <summary>
/// The schema identity a harness run and its replay record must agree on.
/// </summary>
/// <remarks>
/// <para>
/// A state hash is only comparable between two runs that share the content model and the compiled component
/// layout. <see cref="ContentSchema"/> pins the content model version through
/// <see cref="ContentSchemaIdentity"/>, and <see cref="ComponentSchema"/> pins every published component's
/// identity, name, managed size, and replication policy. A component whose layout or policy drifts therefore
/// changes the identity even when the schema version was not bumped.
/// </para>
/// <para>
/// Both hashes are SHA-256 identities derived from text and integers only, so they are identical in every
/// process and on every platform.
/// </para>
/// </remarks>
/// <param name="ContentSchema">The identity of the content model version.</param>
/// <param name="ComponentSchema">The identity of the published component schema catalog.</param>
public readonly record struct HarnessSchemaHashes(ContentHash ContentSchema, ContentHash ComponentSchema)
{
    /// <summary>Gets the identity that combines both schema hashes, content first.</summary>
    public ContentHash Combined => ContentHash.Combine(ContentSchema, ComponentSchema);

    /// <summary>Captures the schema identity of a content snapshot and the compiled component catalog.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <returns>The schema hashes of the run.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    public static HarnessSchemaHashes Capture(ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);

        return new HarnessSchemaHashes(
            ContentSchemaIdentity.Compute(content.SchemaVersion),
            ComponentSchemaHash());
    }

    /// <summary>Computes the identity of the engine's components.</summary>
    /// <returns>The SHA-256 identity of the engine's contract: names, numbers and fields.</returns>
    public static ContentHash ComponentSchemaHash() =>
        ContentHash.From(Encoding.UTF8.GetBytes(RpgShared.Model.ContractHash));
}
