using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Cutscenes;

/// <summary>Ends cutscenes: when their time is up, when the watcher skips and when it cannot go on.</summary>
/// <remarks>
/// Where the scene leaves a watcher is applied as a warp by the effect system, so this one writes no
/// position and needs no order against a game's own movers.
/// </remarks>
[System(
    Name = "rpg.cutscenes",
    Phase = SystemPhase.Simulation,
    Reads = [typeof(CutsceneWatch), typeof(Position), typeof(VitalPools)],
    Writes = [typeof(CutsceneWatch)],
    RunsAfter = ["rpg.custom_vitals", "rpg.equipment"],
    RunsBefore = ["rpg.events", "rpg.effects"],
    Cadence = 1
)]
public sealed class CutsceneSystem : ISystem
{
    private readonly VariableStore? _variables;

    /// <summary>Creates the system.</summary>
    /// <param name="variables">Where scenes left in the middle are remembered.</param>
    public CutsceneSystem(VariableStore? variables = null)
    {
        _variables = variables;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        if (context.Commands is { } commands)
        {
            foreach (ref readonly var skip in commands.Get<PlayerCommand<SkipCutscene>>())
            {
                Skip(context, skip.Actor, skip.Sequence);
            }
        }

        foreach (var watcher in world.Query<CutsceneWatch>())
        {
            var watch = world.Read<CutsceneWatch>(watcher);
            if (!watch.IsWatching)
            {
                Return(context, watcher);
                continue;
            }

            var vitals = world.Has<VitalPools>(watcher) ? world.Read<VitalPools>(watcher) : default;

            // Removed content, death and leaving the map all leave the watcher where they are, and so does
            // being hit in a scene that does not protect.
            if (
                !context.Content.Definitions.Get<CutsceneDefinition>().TryGet(watch.Cutscene, out var definition)
                || (world.Has<VitalPools>(watcher) && vitals.IsDead)
                || (watch.Exposed && vitals.Hp < watch.Health)
                || !world.Has<Position>(watcher)
                || world.Read<Position>(watcher).Map != watch.Map
                || context.Tick.Tick.Value < watch.Started.Value
            )
            {
                Clear(world, watcher);
                continue;
            }

            if (context.Tick.Tick.Value - watch.Started.Value >= definition.Length())
            {
                End(context, watcher, watch, definition);
                continue;
            }

            var (votes, voters) = definition.SkipByVote ? Count(world, watch) : default;
            if (voters > 0 && votes * 2 > voters)
            {
                End(context, watcher, watch, definition);
                continue;
            }

            // Health that came back is what the next blow is measured against.
            var health = watch.Exposed ? vitals.Hp : watch.Health;
            if (health != watch.Health || votes != watch.Votes || voters != watch.Voters)
            {
                using var write = world.Write<CutsceneWatch>(watcher);
                write.Value = watch with { Health = health, Votes = votes, Voters = voters };
            }
        }
    }

    private void Skip(in SystemContext context, EntityHandle actor, uint sequence)
    {
        var world = context.World;
        if (
            !world.Has<CutsceneWatch>(actor)
            || world.Read<CutsceneWatch>(actor) is not { IsWatching: true } watch
            || !context.Content.Definitions.Get<CutsceneDefinition>().TryGet(watch.Cutscene, out var scene)
            || scene.Unskippable
        )
        {
            context.Events?.Emit(
                new CommandRejectedEvent(actor, sequence, CommandRejectionReason.InvalidState, context.Tick.Tick)
            );
            return;
        }

        if (!scene.SkipByVote)
        {
            End(context, actor, watch, scene);
            return;
        }

        // Counted with the others below, which ends it once enough have asked.
        using var write = world.Write<CutsceneWatch>(actor);
        write.Value = watch with { Voted = true };
    }

    // Those watching the same showing of a scene.
    private static (byte Votes, byte Voters) Count(World world, in CutsceneWatch watch)
    {
        byte votes = 0;
        byte voters = 0;
        foreach (var other in world.Query<CutsceneWatch>())
        {
            var theirs = world.Read<CutsceneWatch>(other);
            if (theirs.Cutscene == watch.Cutscene && theirs.Starter == watch.Starter && theirs.Started == watch.Started)
            {
                voters++;
                votes += theirs.Voted ? (byte)1 : (byte)0;
            }
        }

        return (votes, voters);
    }

    // Whoever left in the middle of a scene comes back where it would have left them.
    private void Return(in SystemContext context, EntityHandle player)
    {
        var owner = context.World.Entities.Key(player).Value;
        if (
            _variables is null
            || !_variables.TryGet(VariableScope.Character, owner, CutsceneStarter.Unfinished, out var left)
            || left.TextValue is not { Length: > 0 } text
            || !context.World.Has<Position>(player)
        )
        {
            return;
        }

        _variables.SetText(VariableScope.Character, owner, CutsceneStarter.Unfinished, string.Empty);
        var parts = text.Split(':');
        if (
            parts.Length == 2
            && Guid.TryParse(parts[0], out var scene)
            && Guid.TryParse(parts[1], out var map)
            && context.World.Read<Position>(player).Map.Value == map
            && context
                .Content.Definitions.Get<CutsceneDefinition>()
                .TryGet(new ContentId<CutsceneDefinition>(scene), out var definition)
            && definition.EndsAt is { } tile
        )
        {
            context.Commands?.Add(new EffectRequest(player, player, new WarpEffect(new MapId(map), tile)));
        }
    }

    private void End(
        in SystemContext context,
        EntityHandle watcher,
        in CutsceneWatch watch,
        CutsceneDefinition definition
    )
    {
        Clear(context.World, watcher);
        if (definition.EndsAt is { } tile)
        {
            context.Commands?.Add(new EffectRequest(watcher, watcher, new WarpEffect(watch.Map, tile)));
        }
    }

    private void Clear(World world, EntityHandle watcher)
    {
        _variables?.SetText(
            VariableScope.Character,
            world.Entities.Key(watcher).Value,
            CutsceneStarter.Unfinished,
            string.Empty
        );
        using var write = world.Write<CutsceneWatch>(watcher);
        write.Value = default;
    }
}
