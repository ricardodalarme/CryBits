using CryBits.Content.Definitions.Spells;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Spells;

/// <summary>A player asks to cast a spell they know.</summary>
/// <param name="Spell">The spell.</param>
/// <param name="Target">The chosen character, or none.</param>
[Command("rpg.cast_spell")]
public readonly partial record struct CastSpell(ContentId<SpellDefinition> Spell, EntityHandle Target);
