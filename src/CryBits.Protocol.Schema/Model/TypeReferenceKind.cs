namespace CryBits.Protocol.Schema.Model;

/// <summary>The kind of a schema type reference.</summary>
public enum TypeReferenceKind
{
    /// <summary>A primitive wire type.</summary>
    Primitive = 0,

    /// <summary>A named type resolved against the document's enums.</summary>
    Named = 1,

    /// <summary>An <c>array&lt;T, N&gt;</c> reference.</summary>
    Array = 2,

    /// <summary>An <c>optional&lt;T&gt;</c> reference.</summary>
    Optional = 3,

    /// <summary>A <c>fixed_string&lt;N&gt;</c> reference.</summary>
    FixedString = 4,

    /// <summary>A <c>content_id&lt;T&gt;</c> reference.</summary>
    ContentId = 5,

    /// <summary>An <c>asset_id</c> reference.</summary>
    AssetId = 6,
}
