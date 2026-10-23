namespace CryBits.Protocol.Schema.Model;

/// <summary>
/// The kind of a schema declaration. Enumeration order is the canonical
/// declaration order used by canonicalization: enums, structs, messages,
/// components, commands, events.
/// </summary>
public enum SchemaDeclarationKind
{
    /// <summary>An enumeration declaration.</summary>
    Enum = 0,

    /// <summary>A struct declaration. Structs have no wire id and are embedded by value.</summary>
    Struct = 1,

    /// <summary>A message declaration.</summary>
    Message = 2,

    /// <summary>A component declaration.</summary>
    Component = 3,

    /// <summary>A command declaration.</summary>
    Command = 4,

    /// <summary>An event declaration.</summary>
    Event = 5,
}
