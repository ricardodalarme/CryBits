namespace CryBits.Protocol.Schema.Model;

/// <summary>A reference to a primitive wire type.</summary>
public sealed class PrimitiveTypeReference : TypeReference
{
    /// <summary>Initializes a new primitive type reference.</summary>
    /// <param name="primitive">Primitive kind.</param>
    public PrimitiveTypeReference(PrimitiveKind primitive)
        : base(TypeReferenceKind.Primitive)
    {
        Primitive = primitive;
    }

    /// <summary>Primitive kind.</summary>
    public PrimitiveKind Primitive { get; }
}
