namespace CryBits.Protocol.Schema.Model;

/// <summary>A reference to a named type. Named references must resolve to a declared enum.</summary>
public sealed class NamedTypeReference : TypeReference
{
    /// <summary>Initializes a new named type reference.</summary>
    /// <param name="name">Type name as written in source.</param>
    public NamedTypeReference(string name)
        : base(TypeReferenceKind.Named)
    {
        Name = name ?? throw new System.ArgumentNullException(nameof(name));
    }

    /// <summary>Type name as written in source.</summary>
    public string Name { get; }
}
