namespace CryBits.Protocol.Schema.Model;

/// <summary>A <c>fixed_string&lt;N&gt;</c> type reference.</summary>
public sealed class FixedStringTypeReference : TypeReference
{
    /// <summary>Initializes a new fixed string type reference.</summary>
    /// <param name="length">Maximum byte length.</param>
    public FixedStringTypeReference(int length)
        : base(TypeReferenceKind.FixedString)
    {
        Length = length;
    }

    /// <summary>Maximum byte length.</summary>
    public int Length { get; }
}
