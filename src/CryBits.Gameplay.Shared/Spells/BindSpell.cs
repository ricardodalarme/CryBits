using CryBits.Content.Definitions.Spells;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Spells;

/// <summary>A player puts a spell they know on their hotbar.</summary>
/// <param name="HotbarSlot">The zero-based hotbar slot.</param>
/// <param name="Spell">The spell.</param>
[Command("rpg.bind_spell")]
public readonly partial record struct BindSpell(int HotbarSlot, ContentId<SpellDefinition> Spell);
