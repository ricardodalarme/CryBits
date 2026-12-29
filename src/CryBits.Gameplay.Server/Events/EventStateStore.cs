using CryBits.Gameplay.Server.Services;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// Per-character saved store for running/parked event runs, placeless trigger queues, trigger markers,
/// and chat command cooldowns.
/// </summary>
public sealed class EventStateStore() : CharacterSectionStore(SectionNameValue)
{
    /// <summary>The save section name for event runtime state.</summary>
    public const string SectionNameValue = "rpg.event_state";
}
