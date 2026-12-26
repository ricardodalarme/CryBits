using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>Swing; no target swings the way the actor faces.</summary>
/// <param name="Target">The target.</param>
[Command("rpg.attack")]
public readonly partial record struct Attack(EntityHandle Target);
