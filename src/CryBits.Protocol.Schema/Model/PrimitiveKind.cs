namespace CryBits.Protocol.Schema.Model;

/// <summary>The primitive wire types supported by the schema grammar.</summary>
public enum PrimitiveKind
{
    /// <summary>Unsigned 8-bit integer (<c>u8</c>).</summary>
    U8 = 0,

    /// <summary>Unsigned 16-bit integer (<c>u16</c>).</summary>
    U16 = 1,

    /// <summary>Unsigned 32-bit integer (<c>u32</c>).</summary>
    U32 = 2,

    /// <summary>Unsigned 64-bit integer (<c>u64</c>).</summary>
    U64 = 3,

    /// <summary>Signed 8-bit integer (<c>i8</c>).</summary>
    I8 = 4,

    /// <summary>Signed 16-bit integer (<c>i16</c>).</summary>
    I16 = 5,

    /// <summary>Signed 32-bit integer (<c>i32</c>).</summary>
    I32 = 6,

    /// <summary>Signed 64-bit integer (<c>i64</c>).</summary>
    I64 = 7,

    /// <summary>Boolean value (<c>bool</c>).</summary>
    Bool = 8,

    /// <summary>Length-prefixed UTF-8 text (<c>string</c>).</summary>
    String = 9,

    /// <summary>Length-prefixed opaque byte payload (<c>bytes</c>).</summary>
    Bytes = 10,

    /// <summary>128-bit universally unique identifier (<c>uuid</c>).</summary>
    Uuid = 11,

    /// <summary>A 32-byte SHA-256 content identity (<c>hash32</c>).</summary>
    Hash32 = 12,
}
