namespace CryBits.Content.Definitions.Npcs;

/// <summary>The decision policy an NPC follows when it is idle or provoked.</summary>
public enum NpcBehavior
{
    /// <summary>The NPC stays in place.</summary>
    Idle,

    /// <summary>The NPC wanders around its spawn point.</summary>
    Wander,

    /// <summary>The NPC attacks visible characters.</summary>
    Aggressive,

    /// <summary>The NPC runs away from visible characters.</summary>
    Flee,
}
