using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>Talk to or use an entity.</summary>
/// <param name="Target">The target.</param>
[Command("rpg.interact")]
public readonly partial record struct Interact(EntityHandle Target);
