namespace CryBits.Protocol.Schema.Model;

/// <summary>
/// The kind of a schema declaration. Enumeration order is the canonical
/// declaration order used by canonicalization.
/// </summary>
public enum SchemaDeclarationKind
{
    /// <summary>An enumeration declaration.</summary>
    Enum = 0,

    /// <summary>A component declaration.</summary>
    Component = 1,

    /// <summary>A message declaration.</summary>
    Message = 2,

    /// <summary>A command declaration.</summary>
    Command = 3,

    /// <summary>An event declaration.</summary>
    Event = 4,
}
