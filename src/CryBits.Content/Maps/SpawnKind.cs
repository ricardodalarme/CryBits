namespace CryBits.Content.Maps;

/// <summary>The kind of actor or event a spawn point creates.</summary>
public enum SpawnKind
{
    /// <summary>A player spawn, used for map entry and respawn.</summary>
    Player = 0,

    /// <summary>An NPC placement spawn.</summary>
    Npc = 1,

    /// <summary>A scripted or system event spawn.</summary>
    Event = 2,
}
