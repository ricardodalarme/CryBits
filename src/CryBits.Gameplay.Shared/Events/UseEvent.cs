using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>Use the map event with this index.</summary>
/// <param name="Placement">The placement.</param>
[Command("rpg.event_interact")]
public readonly partial record struct UseEvent(int Placement);
