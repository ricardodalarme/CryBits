using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Spells;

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

    /// <summary>Whether a spell can be taught: the class may learn it, it is new and the book has room.</summary>
    public static bool CanTeach(World world, EntityHandle learner, SpellDefinition spell)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(spell);
        return world.Has<Spellbook>(learner)
            && ClassMayLearn(world, learner, spell)
            && world.Read<Spellbook>(learner).TryLearn(spell.Id, out _);
    }

    /// <summary>Teaches a spell. Fails when <see cref="CanTeach"/> does.</summary>
    public static bool TryTeach(World world, EntityHandle learner, SpellDefinition spell)
    {
        if (!CanTeach(world, learner, spell))
        {
            return false;
        }

        _ = world.Read<Spellbook>(learner).TryLearn(spell.Id, out var book);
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
