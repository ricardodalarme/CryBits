using CryBits.Content.Definitions;
using CryBits.Core.Determinism;
using CryBits.Contracts.Components;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Systems.Spawning;

/// <summary>What an NPC is given when it appears, at first or again.</summary>
internal static class NpcKit
{
    /// <summary>The rare version of a kind, when it has one that exists.</summary>
    internal static NpcDefinition? Rare(in SystemContext context, NpcDefinition kind) =>
        kind.RareVersion is { } id && context.Content.Definitions.Npcs.TryGet(id, out var rare) ? rare : null;

    /// <summary>Chooses which version appears.</summary>
    internal static NpcDefinition Pick(in SystemContext context, NpcDefinition kind, ulong salt)
    {
        if (kind.RareChancePerMille <= 0 || Rare(context, kind) is not { } rare)
        {
            return kind;
        }

        var random = DeterministicRandom.Create(context.Random.Seed(context.Tick.Tick, RandomStream.Ai) ^ 0x72617265UL)
            .Fork(salt);
        return random.NextBool(Math.Min(kind.RareChancePerMille, 1000), 1000) ? rare : kind;
    }

    /// <summary>Whether a version needs the parts for casting or shooting.</summary>
    internal static bool Casts(NpcDefinition definition) =>
        !definition.Spells.IsDefaultOrEmpty
        || definition.Rules.Any(static rule => rule.Spell is not null)
        || definition.Weapon?.Shape == WeaponShape.Projectile;

    /// <summary>The spells a version knows: its list and those its rules cast.</summary>
    internal static Spellbook Book(NpcDefinition definition)
    {
        var book = Spellbook.Empty;
        foreach (var spell in definition.Spells)
        {
            _ = book.TryLearn(spell, out book);
        }

        foreach (var rule in definition.Rules)
        {
            if (rule.Spell is { } spell)
            {
                _ = book.TryLearn(spell, out book);
            }
        }

        return book;
    }
}
