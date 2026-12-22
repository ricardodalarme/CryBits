using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;
using CryBits.Simulation.Contracts.Components;
using System.Buffers.Binary;
using System.Text;

namespace CryBits.Simulation.Harness.Hashing;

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

    /// <summary>Computes the identity of the published component schema catalog.</summary>
    /// <returns>The SHA-256 identity of every registered component schema, in identity order.</returns>
    /// <remarks>
    /// Each entry contributes its identity, its name as length-prefixed UTF-8, its declared managed size, and
    /// its flags. The catalog validates its own order and uniqueness at type initialization, so the hash is a
    /// stable function of the compiled contract.
    /// </remarks>
    public static ContentHash ComponentSchemaHash()
    {
        var schemas = ComponentSchemaCatalog.All;
        var bytes = new List<byte>(schemas.Length * 48);

        for (var index = 0; index < schemas.Length; index++)
        {
            var schema = schemas[index];
            var name = Encoding.UTF8.GetBytes(schema.Name);

            AppendUInt16(bytes, schema.Id);
            AppendInt32(bytes, name.Length);
            bytes.AddRange(name);
            AppendInt32(bytes, schema.Size);
            AppendInt32(bytes, (int)schema.Flags);
        }

        return ContentHash.From(bytes.ToArray());
    }

    /// <summary>Appends a little-endian 16-bit value.</summary>
    private static void AppendUInt16(List<byte> bytes, ushort value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    /// <summary>Appends a little-endian 32-bit value.</summary>
    private static void AppendInt32(List<byte> bytes, int value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }
}
