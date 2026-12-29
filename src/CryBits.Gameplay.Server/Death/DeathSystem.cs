using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Death;

/// <summary>
/// The authoritative death and player-respawn lifecycle of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in PostSimulation after damage and level-up facts are settled. A character whose hit
/// points reach zero is marked dead by state, never by a host tag: movement and pathing stop, the
/// sub-tile position snaps to the occupied tile centre so a corpse never rests between tiles, combat and
/// aggro are cleared, and an <see cref="EntityDiedEvent"/> names the killing blow of the tick when one
/// exists. The entity stays in place while dead. NPC resurrection is W4-I, which owns spawn points and
/// placement overrides; this system records the respawn tick that package consumes in
/// <see cref="NpcState.RespawnTick"/>. W4-I must reset that field when it respawns the NPC, because it is
/// the death sentinel this system checks; the alive sweep below also clears a leftover ledger if W4-I
/// forgets.
/// </para>
/// <para>
/// Players respawn here. Until a dedicated player respawn component exists, the shared
/// <see cref="Spawn"/> is the death ledger: death writes the class's start tile and the
/// respawn tick, and respawn removes it again through the structural command buffer. This keeps the
/// pending respawn in authoritative component state instead of a hidden field on the system, so a
/// replay of the tick produces the same transition. W4-I must ignore <see cref="PlayerProfile"/>
/// entities when it enumerates <see cref="Spawn"/>.
/// </para>
/// <para>
/// A same-zone respawn commits immediately in this zone, including onto another map of the same zone. When
/// the class start belongs to another zone, the system does not move the corpse onto that map: it writes a
/// <see cref="ZoneTransfer"/> request and leaves the dead player, its spawn ledger, and vitals in place so
/// the host transfers the character between ticks. The target zone's <see cref="DeathSystem"/> then
/// completes the respawn there on the arrival tick. A pending transfer is never requested twice.
/// </para>
/// <para>
/// A respawn never commits onto an occupied or statically blocked tile. The preferred class start is
/// validated against the pinned map content and the zone spatial index excluding the respawning entity;
/// if it is unavailable, the nearest free cardinal neighbour is used in a fixed order, and if none is
/// free the ledger is deferred to the next tick without restoring vitals or moving the corpse.
/// </para>
/// <para>
/// The system draws no randomness, reads no wall clock, and writes only through scoped writes or the
/// structural command buffer. It reconciles <see cref="Simulation.Ecs.Spatial.ZoneSpatialIndex"/> after the respawn move so no
/// occupancy entry is left on the death tile.
/// </para>
/// </remarks>
[System(
    Name = "rpg.death",
    Phase = SystemPhase.PostSimulation,
    Reads = [
        typeof(VitalPools),
        typeof(Position),
        typeof(PlayerProfile),
        typeof(NpcState),
        typeof(NpcMind),
        typeof(Spawn),
        typeof(ProgressionState),
        typeof(EquipmentState),
        typeof(CustomVitals),
        typeof(PendingLevelReward),
        typeof(EventViews),
        typeof(SummonState),
        typeof(DeathLocation),
        typeof(RespawnLocation),
    ],
    Writes = [
        typeof(CustomVitals),
        typeof(PendingLevelReward),
        typeof(ProgressionState),
        typeof(VitalPools),
        typeof(AttackState),
        typeof(Aggro),
        typeof(Position),
        typeof(MovementState),
        typeof(PathFollow),
        typeof(ZoneTransfer),
        typeof(Spawn),
        typeof(NpcState),
        typeof(DeathLocation),
    ],
    RunsAfter = ["rpg.progression"],
    Cadence = 1
)]
public sealed class DeathSystem : ISystem
{
    // A ledger tick for a death already charged whose wait has not started.
    private const long WaitNotStarted = -1;

    // Walking back is noticed a few times a second, not on every tick.
    private const int ReachCheckTicks = 8;

    private readonly DeathRewards _rewards;
    private readonly PlayerRespawner _respawner = new();

    /// <summary>Initializes the death system.</summary>
    /// <param name="parties">
    /// The party registry that decides who shares a kill, or <see langword="null"/> when the host has no
    /// parties and the killer keeps the whole award.
    /// </param>
    public DeathSystem(IPartyQuery? parties = null)
    {
        _rewards = new DeathRewards(parties);
    }

    /// <summary>
    /// The ledger of a player loaded from a save while dead. That death was charged before it was saved, so
    /// this brings the player back after the wait and takes nothing more.
    /// </summary>
    /// <param name="content">The published content.</param>
    /// <param name="characterClass">The character's class.</param>
    /// <param name="map">The map the character lies on.</param>
    public static Spawn LoadedDead(ContentSnapshot content, ClassDefinition characterClass, MapId map)
    {
        ArgumentNullException.ThrowIfNull(content);

        var place = DeathPenalty.ReturnPlace(
            content.Maps.TryGet(map, out var found) ? found.Definition : null,
            characterClass
        );
        return new Spawn(ContentId<NpcDefinition>.Empty, place.Position, 0, WaitNotStarted, place.Map);
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var events = context.Events;
        var damage = events is null ? [] : events.Read<DamageDealtEvent>();

        foreach (var handle in world.Query<VitalPools, Position>())
        {
            var vitals = world.Read<VitalPools>(handle);
            var isNpc = world.Has<NpcState>(handle);

            if (!vitals.IsDead)
            {
                PlayerRespawner.ClearStaleLedger(context, world, handle, isNpc);
                if (!isNpc && context.Tick.Tick.Value % ReachCheckTicks == 0)
                {
                    PlayerRespawner.ForgetReachedDeathPlace(world, handle);
                }

                continue;
            }

            if (isNpc)
            {
                HandleNpc(context, world, handle, damage);
                continue;
            }

            if (world.Has<PlayerProfile>(handle))
            {
                HandlePlayer(context, world, handle, damage);
            }
        }
    }

    /// <summary>
    /// Records an NPC death once, rewards the killer, and schedules the respawn tick W4-I consumes.
    /// </summary>
    private void HandleNpc(
        in SystemContext context,
        World world,
        EntityHandle handle,
        ReadOnlySpan<DamageDealtEvent> damage
    )
    {
        var npc = world.Read<NpcState>(handle);

        // NpcState.RespawnTick is the NPC death sentinel. W4-I resets it when it respawns the NPC and
        // does not clear Spawn.RespawnAtTick, so that field must never gate the death transition.
        if (npc.RespawnTick != 0)
        {
            return;
        }

        var spawn = world.Has<Spawn>(handle) ? world.Read<Spawn>(handle) : default;
        var hasSpawn = world.Has<Spawn>(handle);
        var tick = context.Tick.Tick.Value;
        var isSummon =
            npc.SpawnIndex == SummonState.SpawnIndex
            || (world.Components.TryGet<SummonState>(out _) && world.Has<SummonState>(handle));
        var respawnAt = isSummon
            ? long.MaxValue
            : PlayerRespawner.RespawnTick(tick, spawn.RespawnSeconds, context.Tick.Rate.Hertz);

        var killer = DeathRewards.ResolveDeath(context, world, handle, damage);
        // Helpers come again and again, and summons are their owner's tool, so neither is worth a kill.
        if (killer is { } attacker && npc.SpawnIndex != NpcKit.HelperSpawnIndex && !isSummon)
        {
            _rewards.AwardKill(context, world, attacker, npc);
        }

        if (hasSpawn)
        {
            using var write = world.Write<Spawn>(handle);
            write.Value = spawn with { RespawnAtTick = respawnAt };
        }

        using (var write = world.Write<NpcState>(handle))
        {
            write.Value = npc with { Target = EntityHandle.None, RespawnTick = respawnAt };
        }
    }

    /// <summary>Records a player death and brings the player back on the respawn tick.</summary>
    private void HandlePlayer(
        in SystemContext context,
        World world,
        EntityHandle handle,
        ReadOnlySpan<DamageDealtEvent> damage
    )
    {
        if (world.Has<Spawn>(handle))
        {
            var spawn = world.Read<Spawn>(handle);
            if (spawn.RespawnAtTick == WaitNotStarted)
            {
                var place = PlayerRespawner.ResolveReturnPlace(context, world, handle);
                using var write = world.Write<Spawn>(handle);
                write.Value = spawn with
                {
                    SpawnMap = place.Map,
                    SpawnTile = place.Position,
                    RespawnAtTick = PlayerRespawner.RespawnTick(
                        context.Tick.Tick.Value,
                        context.Content.Rules.Death.RespawnSeconds,
                        context.Tick.Rate.Hertz
                    ),
                };
                return;
            }

            if (spawn.RespawnAtTick != 0)
            {
                if (spawn.RespawnAtTick <= context.Tick.Tick.Value)
                {
                    _respawner.Respawn(context, world, handle, spawn);
                }

                return;
            }
        }

        var tick = context.Tick.Tick.Value;
        var respawnAt = PlayerRespawner.RespawnTick(
            tick,
            context.Content.Rules.Death.RespawnSeconds,
            context.Tick.Rate.Hertz
        );

        DeathRewards.ResolveDeath(context, world, handle, damage);
        var at = world.Read<Position>(handle);
        DeathPlace.Record(world, handle, at.Map, at.Tile);

        DeathRewards.TakeExperience(context, world, handle);
        PlayerRespawner.Schedule(context, world, handle, respawnAt);
    }
}
