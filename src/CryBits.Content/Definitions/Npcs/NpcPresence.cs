namespace CryBits.Content.Definitions.Npcs;

/// <summary>When an NPC is in the world.</summary>
public enum NpcPresence
{
    /// <summary>Day and night.</summary>
    Always = 0,

    /// <summary>Only by day.</summary>
    ByDay = 1,

    /// <summary>Only by night.</summary>
    ByNight = 2,
}
