using CryBits.Core.Ids;

namespace CryBits.Gameplay.Server.Events;

/// <summary>The short-lived part of one player's event state that is looked at again next tick.</summary>
internal sealed class EventSession
{
    public long Seen;
    public long Entered;
    public MapId Map;
    public bool Dirty;

    // Whose hidden NPCs were read from the variables; a player back in the zone is a new entity.
    public EntityHandle Sighted = EntityHandle.None;

    // Kept until no run is active: the door that brought the player may still be running.
    public bool Arriving { get; set; }
    public int Taken;
    public int WalkStep = -1;
    public int SceneStep = -1;
    public EntityHandle Walker;
    public long TakenSince = -1;
    public long HeldSince = -1;
    public bool Looped;
    public long ResumeAt;
    public readonly HashSet<Guid> Standing = [];

    public bool IsSettled(long tick) => tick - Entered >= EventSystem.SettleTicks;
}
