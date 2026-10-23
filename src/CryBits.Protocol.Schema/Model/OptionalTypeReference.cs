namespace CryBits.Protocol.Schema.Model;

/// <summary>An <c>optional&lt;T&gt;</c> type reference.</summary>
public sealed class OptionalTypeReference : TypeReference
{
    /// <summary>Initializes a new optional type reference.</summary>
    /// <param name="element">Wrapped type.</param>
    public OptionalTypeReference(TypeReference element)
        : base(TypeReferenceKind.Optional)
    {
        Element = element ?? throw new System.ArgumentNullException(nameof(element));
    }

    /// <summary>Wrapped type.</summary>
    public TypeReference Element { get; }
}
