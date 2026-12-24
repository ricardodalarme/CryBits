using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Systems.Spells;

/// <summary>What a character may learn.</summary>
public static class SpellRules
{
    /// <summary>Whether a player's class may learn a spell. Characters without a class may learn any.</summary>
    public static bool ClassMayLearn(World world, EntityHandle learner, SpellDefinition spell)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(spell);
        return spell.Classes.IsDefaultOrEmpty
            || !world.Has<PlayerProfile>(learner)
            || spell.Classes.Contains(world.Read<PlayerProfile>(learner).Class);
    }

    /// <summary>Teaches a spell. Fails when the class may not learn it, it is known already or the book is full.</summary>
    public static bool TryTeach(World world, EntityHandle learner, SpellDefinition spell)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(spell);
        if (!world.Has<Spellbook>(learner)
            || !ClassMayLearn(world, learner, spell)
            || !world.Read<Spellbook>(learner).TryLearn(spell.Id, out var book))
        {
            return false;
        }

        using var write = world.Write<Spellbook>(learner);
        write.Value = book;
        return true;
    }

    /// <summary>The spell with a key, or <see langword="null"/>.</summary>
    public static SpellDefinition? ByKey(CryBits.Content.Catalogs.ContentSnapshot content, string key)
    {
        ArgumentNullException.ThrowIfNull(content);
        foreach (var spell in content.Definitions.Spells.Items)
        {
            if (string.Equals(spell.Key, key, StringComparison.Ordinal))
            {
                return spell;
            }
        }

        return null;
    }
}
