namespace CryBits.Protocol.Schema.Model;

/// <summary>A <c>content_id&lt;T&gt;</c> type reference. The name is an opaque content type.</summary>
public sealed class ContentIdTypeReference : TypeReference
{
    /// <summary>Initializes a new content id type reference.</summary>
    /// <param name="typeName">Qualified content type name as written in source.</param>
    public ContentIdTypeReference(string typeName)
        : base(TypeReferenceKind.ContentId)
    {
        TypeName = typeName ?? throw new System.ArgumentNullException(nameof(typeName));
    }

    /// <summary>Qualified content type name as written in source.</summary>
    public string TypeName { get; }
}
