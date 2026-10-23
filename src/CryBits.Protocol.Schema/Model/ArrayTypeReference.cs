namespace CryBits.Protocol.Schema.Model;

/// <summary>An <c>array&lt;T, N&gt;</c> type reference.</summary>
public sealed class ArrayTypeReference : TypeReference
{
    /// <summary>Initializes a new array type reference.</summary>
    /// <param name="element">Element type.</param>
    /// <param name="length">Declared maximum element count.</param>
    public ArrayTypeReference(TypeReference element, int length)
        : base(TypeReferenceKind.Array)
    {
        Element = element ?? throw new System.ArgumentNullException(nameof(element));
        Length = length;
    }

    /// <summary>Element type.</summary>
    public TypeReference Element { get; }

    /// <summary>Declared maximum element count.</summary>
    public int Length { get; }
}
