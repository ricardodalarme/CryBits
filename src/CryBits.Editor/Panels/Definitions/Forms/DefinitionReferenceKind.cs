namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>What catalog a reference field points at.</summary>
public enum DefinitionReferenceKind
{
    /// <summary>Not a reference.</summary>
    None = 0,

    /// <summary>A binary asset.</summary>
    Asset = 1,

    /// <summary>A class definition.</summary>
    Class = 2,

    /// <summary>An item definition.</summary>
    Item = 3,

    /// <summary>An NPC definition.</summary>
    Npc = 4,

    /// <summary>A shop definition.</summary>
    Shop = 5,

    /// <summary>A tileset definition.</summary>
    Tileset = 6,

    /// <summary>A dialogue definition.</summary>
    Dialogue = 7,

    /// <summary>A quest definition.</summary>
    Quest = 8,

    /// <summary>A map definition.</summary>
    Map = 9,

    /// <summary>A definition type a module added.</summary>
    Definition = 10,
}
