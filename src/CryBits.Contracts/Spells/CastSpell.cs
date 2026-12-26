using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Spells;

/// <summary>A player asks to cast a spell they know.</summary>
/// <param name="Spell">The spell.</param>
/// <param name="Target">The chosen character, or none.</param>
[Command("rpg.cast_spell")]
public readonly partial record struct CastSpell(ContentId<SpellDefinition> Spell, EntityHandle Target);
