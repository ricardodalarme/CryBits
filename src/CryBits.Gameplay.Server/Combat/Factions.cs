using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Combat;

/// <summary>Which NPCs are against each other.</summary>
internal static class Factions
{
    /// <summary>The definition of an NPC, or <see langword="null"/> for anything else.</summary>
    internal static NpcDefinition? Of(ContentSnapshot content, World world, EntityHandle entity) =>
        !entity.IsNone
        && world.Entities.IsAlive(entity)
        && world.Has<NpcState>(entity)
        && content.Definitions.Npcs.TryGet(world.Read<NpcState>(entity).Definition, out var definition)
            ? definition
            : null;

    /// <summary>Whether one kind attacks the faction of another on sight.</summary>
    internal static bool Hunts(NpcDefinition hunter, NpcDefinition prey) =>
        prey.Faction.Length > 0 && hunter.Enemies.Contains(prey.Faction);

    /// <summary>Whether either of two NPCs attacks the other's faction.</summary>
    internal static bool Hostile(ContentSnapshot content, World world, EntityHandle left, EntityHandle right) =>
        Of(content, world, left) is { } first
        && Of(content, world, right) is { } second
        && (Hunts(first, second) || Hunts(second, first));

    /// <summary>
    /// Whether an NPC's sweep, shot or spell can land on someone: an enemy, whoever it is angry at, and any
    /// player when it attacks players on sight.
    /// </summary>
    internal static bool MayStrike(ContentSnapshot content, World world, EntityHandle npc, EntityHandle target)
    {
        if (NpcSight.Apart(world, npc, target))
        {
            return false;
        }

        if (world.Components.TryGet<SummonState>(out _) && world.Has<SummonState>(npc))
        {
            var credit = FightRules.Credit(world, npc);
            if (credit != npc)
            {
                if (world.Has<PlayerProfile>(credit))
                {
                    return target != credit && (world.Has<PlayerProfile>(target) || world.Has<NpcState>(target));
                }

                return MayStrike(content, world, credit, target);
            }
        }

        if (world.Has<PlayerProfile>(target))
        {
            if (Of(content, world, npc)?.Behavior == NpcBehavior.Aggressive)
            {
                return true;
            }
        }
        else if (!world.Has<NpcState>(target))
        {
            return false;
        }
        else if (Hostile(content, world, npc, target))
        {
            return true;
        }

        if (world.Components.TryGet<NpcMind>(out _) && world.Has<NpcMind>(npc))
        {
            foreach (var entry in world.Read<NpcMind>(npc).Threat)
            {
                if (entry.Foe == target)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
