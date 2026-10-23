namespace CryBits.Protocol.Schema.Model;

/// <summary>Base type for schema type references.</summary>
public abstract class TypeReference
{
    /// <summary>Initializes a new type reference.</summary>
    /// <param name="typeKind">The kind of reference.</param>
    protected TypeReference(TypeReferenceKind typeKind)
    {
        TypeKind = typeKind;
    }

    /// <summary>The kind of this type reference.</summary>
    public TypeReferenceKind TypeKind { get; }
}
