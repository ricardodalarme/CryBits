namespace CryBits.Editor.Panels.Maps;

/// <summary>
/// The active map authoring tool.
/// </summary>
/// <remarks>
/// The tool only decides which typed edit a gesture stages; every edit goes through the workspace
/// session. Tools therefore share undo/redo, validation, and the publish log with every other editor
/// module instead of owning a parallel document state.
/// </remarks>
public enum MapToolKind
{
    /// <summary>Selects a tile and shows it in the inspector without editing.</summary>
    Select = 0,

    /// <summary>Paints the active palette tile on the active layer.</summary>
    Paint = 1,

    /// <summary>Clears the active layer tile back to the default tile.</summary>
    Erase = 2,

    /// <summary>Toggles the collision mask of the clicked tile.</summary>
    Collision = 3,

    /// <summary>Assigns or clears the authored tile attribute of the clicked tile.</summary>
    Attribute = 4,

    /// <summary>Places a named player spawn on the clicked tile.</summary>
    Spawn = 5,

    /// <summary>Places an NPC placement on the clicked tile.</summary>
    Npc = 6,

    /// <summary>Adds a warp from the clicked tile to the configured target.</summary>
    Warp = 7,

    /// <summary>Places a ready-made object such as a chest or a door.</summary>
    Object = 8,
}
