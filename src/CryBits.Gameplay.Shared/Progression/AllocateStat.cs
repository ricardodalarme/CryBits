using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>Spend a stat point; an empty stat key names the attribute.</summary>
/// <param name="Attribute">The attribute.</param>
/// <param name="Stat">The stat.</param>
[Command("rpg.allocate_stat")]
public readonly partial record struct AllocateStat(AttributeKind Attribute, string Stat);
