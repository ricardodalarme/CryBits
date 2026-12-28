using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Cutscenes;

/// <summary>
/// Starts cutscenes. Map events use it, and so can a module's systems: a system that starts one declares
/// that it writes <see cref="CutsceneWatch"/>.
/// </summary>
public static class CutsceneStarter
{
    /// <summary>How near to the player, in tiles, a party member must be to be brought into a scene.</summary>
    public const int GatherTiles = 6;

    // A character variable naming the scene and map of one still being watched, so that who leaves in the
    // middle comes back where it ends.
    internal const string Unfinished = "rpg.cutscene.unfinished";

    /// <summary>
    /// Starts a scene for a player, and for their party members near them when the scene is made for one.
    /// Whoever is down or already watching a scene is left out.
    /// </summary>
    /// <param name="world">The world the players are in.</param>
    /// <param name="content">The game's content.</param>
    /// <param name="tick">The tick the scene starts on.</param>
    /// <param name="player">Who the scene starts for.</param>
    /// <param name="cutscene">The scene.</param>
    /// <param name="parties">Who is partied with whom.</param>
    /// <param name="variables">
    /// Where to remember who is watching and who has seen it; <see langword="null"/> remembers neither.
    /// </param>
    /// <param name="once">Whether a character who has seen it is left out.</param>
    /// <returns><see langword="false"/> when nobody could start watching.</returns>
    public static bool TryStart(
        World world,
        ContentSnapshot content,
        Tick tick,
        EntityHandle player,
        ContentId<CutsceneDefinition> cutscene,
        IPartyQuery? parties = null,
        VariableStore? variables = null,
        bool once = true
    )
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);
        if (
            !content.Definitions.Get<CutsceneDefinition>().TryGet(cutscene, out var definition)
            || definition.Length() == 0
            || !world.Has<Position>(player)
        )
        {
            return false;
        }

        var starter = world.Entities.Key(player);
        var at = world.Read<Position>(player);
        var watch = new CutsceneWatch(cutscene, starter, tick, at.Map) { Exposed = definition.EndsWhenHit };
        var started = Watch(world, player, watch, variables, once);
        if (definition.Audience != CutsceneAudience.Party || parties is null)
        {
            return started;
        }

        Span<EntityKey> members = stackalloc EntityKey[PartyRegistry.MaxMembers];
        var count = parties.CopyPartyMembers(starter, members);
        foreach (var other in world.Query<PlayerProfile, Position>())
        {
            if (
                other != player
                && members[..count].Contains(world.Entities.Key(other))
                && IsNear(at, world.Read<Position>(other))
            )
            {
                started |= Watch(world, other, watch, variables, once);
            }
        }

        return started;
    }

    /// <summary>Whether anyone is still watching a scene this player started.</summary>
    public static bool IsPlaying(World world, EntityKey starter)
    {
        ArgumentNullException.ThrowIfNull(world);
        foreach (var watcher in world.Query<CutsceneWatch>())
        {
            var watch = world.Read<CutsceneWatch>(watcher);
            if (watch.IsWatching && watch.Starter == starter)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNear(in Position starter, in Position other) =>
        other.Map == starter.Map
        && Math.Abs(other.Tile.X - starter.Tile.X) <= GatherTiles
        && Math.Abs(other.Tile.Y - starter.Tile.Y) <= GatherTiles;

    private static bool Watch(
        World world,
        EntityHandle player,
        in CutsceneWatch watch,
        VariableStore? variables,
        bool once
    )
    {
        if (
            !world.Has<CutsceneWatch>(player)
            || world.Read<CutsceneWatch>(player).IsWatching
            || (world.Has<VitalPools>(player) && world.Read<VitalPools>(player).IsDead)
        )
        {
            return false;
        }

        // Marked as it starts, so leaving in the middle does not play it again.
        var owner = world.Entities.Key(player).Value;
        if (variables is not null)
        {
            var seen = $"rpg.cutscene.{watch.Cutscene.Value:N}";
            if (once && variables.GetSwitch(VariableScope.Character, owner, seen))
            {
                return false;
            }

            variables.SetSwitch(VariableScope.Character, owner, seen, true);
            variables.SetText(
                VariableScope.Character,
                owner,
                Unfinished,
                $"{watch.Cutscene.Value:N}:{watch.Map.Value:N}"
            );
        }

        using var write = world.Write<CutsceneWatch>(player);
        write.Value = watch with { Health = world.Has<VitalPools>(player) ? world.Read<VitalPools>(player).Hp : 0 };
        return true;
    }
}
