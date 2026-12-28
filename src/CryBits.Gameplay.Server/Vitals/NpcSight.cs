using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Vitals;

/// <summary>Which NPCs a player can see, after what events hid from them.</summary>
public static class NpcSight
{
    /// <summary>
    /// Whether one of the two is an NPC the other, a player, has hidden. Neither sees, harms or talks to the
    /// other then.
    /// </summary>
    public static bool Apart(World world, EntityHandle left, EntityHandle right) =>
        Hides(world, left, right) || Hides(world, right, left);

    private static bool Hides(World world, EntityHandle player, EntityHandle npc)
    {
        if (
            !world.Components.TryGet<HiddenNpcs>(out _)
            || !world.Entities.IsAlive(player)
            || !world.Has<HiddenNpcs>(player)
        )
        {
            return false;
        }

        ref readonly var hidden = ref world.Read<HiddenNpcs>(player);
        return hidden.Count > 0
            && world.Components.TryGet<NpcState>(out _)
            && world.Entities.IsAlive(npc)
            && world.Has<NpcState>(npc)
            && hidden.Contains(world.Read<NpcState>(npc).Definition);
    }
}
