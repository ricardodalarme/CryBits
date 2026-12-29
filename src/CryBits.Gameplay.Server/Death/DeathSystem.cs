using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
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
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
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
/// structural command buffer. It reconciles <see cref="ZoneSpatialIndex"/> after the respawn move so no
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

    private readonly IPartyQuery? _parties;
    private readonly VariableStore? _variables;
    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private ZoneSpatialIndex? _collisionSpatial;

    /// <summary>Initializes the death system.</summary>
    /// <param name="parties">
    /// The party registry that decides who shares a kill, or <see langword="null"/> when the host has no
    /// parties and the killer keeps the whole award.
    /// </param>
    /// <param name="variables">
    /// The character variables that remember where a player died, or <see langword="null"/> to remember nothing.
    /// </param>
    public DeathSystem(IPartyQuery? parties = null, VariableStore? variables = null)
    {
        _parties = parties;
        _variables = variables;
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
                ClearStaleLedger(context, world, handle, isNpc);
                if (!isNpc && context.Tick.Tick.Value % ReachCheckTicks == 0)
                {
                    ForgetReachedDeathPlace(world, handle);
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

    private static void ForgetReachedDeathPlace(World world, EntityHandle handle)
    {
        if (!world.Has<PlayerProfile>(handle))
        {
            return;
        }

        if (!DeathPlace.TryGet(world, handle, out var map, out var tile))
        {
            return;
        }

        var at = world.Read<Position>(handle);
        if (
            at.Map == map
            && Math.Abs((long)at.Tile.X - tile.X) <= DeathPlace.ReachTiles
            && Math.Abs((long)at.Tile.Y - tile.Y) <= DeathPlace.ReachTiles
        )
        {
            DeathPlace.Forget(world, handle);
        }
    }

    /// <summary>
    /// Clears a respawn ledger left behind by an external revive, so the next death is not instant.
    /// </summary>
    private static void ClearStaleLedger(in SystemContext context, World world, EntityHandle handle, bool isNpc)
    {
        if (world.Has<Spawn>(handle))
        {
            var spawn = world.Read<Spawn>(handle);
            if (spawn.RespawnAtTick != 0)
            {
                using (var write = world.Write<Spawn>(handle))
                {
                    write.Value = spawn with { RespawnAtTick = 0 };
                }

                // An external revive cancels only the cross-zone respawn request this player wrote; a warp
                // that happened to be pending in the same window is left for the host.
                if (!isNpc)
                {
                    CancelRespawnTransfer(context, world, handle);
                }
            }
        }

        if (isNpc)
        {
            var npc = world.Read<NpcState>(handle);
            if (npc.RespawnTick != 0)
            {
                using var write = world.Write<NpcState>(handle);
                write.Value = npc with { RespawnTick = 0 };
            }
        }
    }

    /// <summary>
    /// Cancels a pending transfer only when it names this player's recorded return place, which
    /// is the shape <see cref="RequestRespawnTransfer"/> writes.
    /// </summary>
    private static void CancelRespawnTransfer(in SystemContext context, World world, EntityHandle handle)
    {
        if (!world.Has<ZoneTransfer>(handle) || !world.Has<PlayerProfile>(handle))
        {
            return;
        }

        var transfer = world.Read<ZoneTransfer>(handle);
        if (!transfer.HasTarget)
        {
            return;
        }

        if (!context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var definition))
        {
            return;
        }

        var ledger = world.Read<Spawn>(handle);
        var place = DeathPenalty.RecordedPlace(context.Content.Maps, definition, ledger.SpawnMap, ledger.SpawnTile);
        if (
            place.Map != transfer.TargetMap
            || !IsRespawnTile(place.Position, transfer.TargetPosition)
            || !context.Content.Maps.TryGet(transfer.TargetMap, out var targetMap)
            || targetMap.Definition.Zone != transfer.TargetZone
        )
        {
            return;
        }

        using var clear = world.Write<ZoneTransfer>(handle);
        clear.Value = default;
    }

    /// <summary>Whether a respawn tile is the preferred start or one of its cardinal neighbours.</summary>
    private static bool IsRespawnTile(TilePosition start, TilePosition tile)
    {
        if (tile == start)
        {
            return true;
        }

        var dx = (long)tile.X - start.X;
        var dy = (long)tile.Y - start.Y;
        return (dx == 0 && (dy == 1 || dy == -1)) || (dy == 0 && (dx == 1 || dx == -1));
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
        var respawnAt = isSummon ? long.MaxValue : RespawnTick(tick, spawn.RespawnSeconds, context.Tick.Rate.Hertz);

        var killer = ResolveDeath(context, world, handle, damage);
        // Helpers come again and again, and summons are their owner's tool, so neither is worth a kill.
        if (killer is { } attacker && npc.SpawnIndex != NpcKit.HelperSpawnIndex && !isSummon)
        {
            AwardKill(context, world, attacker, npc);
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
                var place = ResolveReturnPlace(context, world, handle);
                using var write = world.Write<Spawn>(handle);
                write.Value = spawn with
                {
                    SpawnMap = place.Map,
                    SpawnTile = place.Position,
                    RespawnAtTick = RespawnTick(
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
                    RespawnPlayer(context, world, handle, spawn);
                }

                return;
            }
        }

        var tick = context.Tick.Tick.Value;
        var respawnAt = RespawnTick(tick, context.Content.Rules.Death.RespawnSeconds, context.Tick.Rate.Hertz);

        ResolveDeath(context, world, handle, damage);
        var at = world.Read<Position>(handle);
        DeathPlace.Record(world, handle, at.Map, at.Tile);

        TakeExperience(context, world, handle);
        SchedulePlayerRespawn(context, world, handle, respawnAt);
    }

    /// <summary>Takes the share of the level's experience the map's death rule asks for.</summary>
    private static void TakeExperience(in SystemContext context, World world, EntityHandle handle)
    {
        if (!world.Has<ProgressionState>(handle))
        {
            return;
        }

        var progression = world.Read<ProgressionState>(handle);
        context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var characterClass);
        var left = DeathPenalty.ExperienceAfter(
            context.Content.Rules.Progression,
            characterClass,
            progression.Level,
            progression.Experience,
            DeathPenalty.Percent(context.Content.Rules.Death, DeathMap(context, world, handle), progression.Level)
        );
        if (left != progression.Experience)
        {
            using var write = world.Write<ProgressionState>(handle);
            write.Value = progression with { Experience = left };
        }
    }

    // A dead character stays where it died, so its position names the map whose rules apply.
    private static MapDefinition? DeathMap(in SystemContext context, World world, EntityHandle handle) =>
        context.Content.Maps.TryGet(world.Read<Position>(handle).Map, out var map) ? map.Definition : null;

    /// <summary>Clears the transient combat state, snaps the corpse to its tile, and emits the death fact.</summary>
    private static EntityHandle? ResolveDeath(
        in SystemContext context,
        World world,
        EntityHandle handle,
        ReadOnlySpan<DamageDealtEvent> damage
    )
    {
        var position = world.Read<Position>(handle);
        var center = position.Tile.ToWorldCenter();

        if (position.World != center)
        {
            position = position with { World = center };
            using var write = world.Write<Position>(handle);
            write.Value = position;
        }

        if (world.Has<AttackState>(handle))
        {
            using var write = world.Write<AttackState>(handle);
            write.Value = new AttackState(EntityHandle.None, 0, 0);
        }

        if (world.Has<Aggro>(handle))
        {
            using var write = world.Write<Aggro>(handle);
            write.Value = new Aggro(EntityHandle.None, 0, 0);
        }

        if (world.Has<PathFollow>(handle))
        {
            using var write = world.Write<PathFollow>(handle);
            write.Value = PathFollow.Empty;
        }

        if (world.Has<MovementState>(handle))
        {
            var movement = world.Read<MovementState>(handle);
            using var write = world.Write<MovementState>(handle);
            write.Value = new MovementState(0, MovementMode.Walk, movement.SpeedUnitsPerTick, Moving: false);
        }

        if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
        {
            using var write = world.Write<ZoneTransfer>(handle);
            write.Value = default;
        }

        var killer = CreditPlayer(world, handle, FindKiller(world, handle, damage));
        context.Events?.Emit(new EntityDiedEvent(handle, killer, context.Tick.Tick));
        return killer;
    }

    // A player who helped bring an NPC down is not robbed of the kill by another NPC landing the last blow.
    private static EntityHandle? CreditPlayer(World world, EntityHandle victim, EntityHandle? killer)
    {
        if (killer is not { } last0 || !world.Entities.IsAlive(last0))
        {
            return killer;
        }

        var last = FightRules.Credit(world, last0);
        if (!world.Has<NpcState>(last) || !world.Components.TryGet<NpcMind>(out _) || !world.Has<NpcMind>(victim))
        {
            return last;
        }

        var found = last;
        var most = 0;
        var mind = world.Read<NpcMind>(victim);
        for (var slot = 0; slot < NpcMind.ThreatCapacity; slot++)
        {
            var entry = mind.Threat[slot];
            if (!mind.HarmedBy(slot) || entry.Amount <= most || entry.Foe.IsNone || !world.Entities.IsAlive(entry.Foe))
            {
                continue;
            }

            var credited = FightRules.Credit(world, entry.Foe);
            if (world.Entities.IsAlive(credited) && world.Has<PlayerProfile>(credited))
            {
                (found, most) = (credited, entry.Amount);
            }
        }

        return found;
    }

    /// <summary>
    /// Gives the NPC's experience reward to a player killer. When the killer is in a party, the authored
    /// party share of the reward is split evenly among the killer and the living members on the killer's
    /// map; the killer also keeps the part that is not shared, and the division remainder is dropped.
    /// </summary>
    private void AwardKill(in SystemContext context, World world, EntityHandle killer, in NpcState npc)
    {
        if (
            !world.Has<PlayerProfile>(killer)
            || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition)
            || definition.ExperienceReward <= 0
        )
        {
            return;
        }

        var rules = context.Content.Rules.Progression;
        var reward = definition.ExperienceReward;
        Span<EntityHandle> sharers = stackalloc EntityHandle[PartyRegistry.MaxMembers];
        var count = CollectSharers(world, killer, sharers);
        if (count < 2)
        {
            GiveKillExperience(context, killer, reward, definition.Level, 1);
            return;
        }

        var pool = PartyExperienceSplit.PartyPool(reward, rules.PartySharePercent);
        var share = PartyExperienceSplit.ShareOfPool(pool, count);

        for (var index = 0; index < count; index++)
        {
            var member = sharers[index];
            GiveKillExperience(
                context,
                member,
                member == killer ? reward - pool + share : share,
                definition.Level,
                count
            );
        }
    }

    /// <summary>Collects the killer's party members that share a kill, in join order.</summary>
    private int CollectSharers(World world, EntityHandle killer, Span<EntityHandle> sharers)
    {
        if (_parties is null || !world.Has<Position>(killer))
        {
            return 0;
        }

        Span<EntityKey> members = stackalloc EntityKey[PartyRegistry.MaxMembers];
        var memberCount = _parties.CopyPartyMembers(world.Entities.Key(killer), members);
        var map = world.Read<Position>(killer).Map;
        var count = 0;

        for (var index = 0; index < memberCount; index++)
        {
            foreach (var player in world.Query<PlayerProfile, VitalPools, Position>())
            {
                if (world.Entities.Key(player) != members[index])
                {
                    continue;
                }

                if (
                    player == killer
                    || (!world.Read<VitalPools>(player).IsDead && world.Read<Position>(player).Map == map)
                )
                {
                    sharers[count++] = player;
                }

                break;
            }
        }

        return count;
    }

    // Scales one member's part by the level gap to the enemy and the party bonus before awarding it.
    private static void GiveKillExperience(
        in SystemContext context,
        EntityHandle handle,
        long amount,
        int enemyLevel,
        int sharers
    )
    {
        var rules = context.Content.Rules.Progression;
        if (context.World.Has<ProgressionState>(handle))
        {
            var level = context.World.Read<ProgressionState>(handle).Level;
            amount = ExperienceCurve.ScaleForLevelDifference(
                amount,
                level,
                enemyLevel,
                rules.LevelDifferenceScalePercent
            );
        }

        GiveExperience(
            context,
            handle,
            ExperienceCurve.ApplyBonuses(
                amount,
                rules.ExperienceBonusPerMille,
                sharers,
                rules.PartyBonusPerMemberPerMille,
                restedBonusPerMille: 0
            )
        );
    }

    /// <summary>Publishes one award and applies it in the same phase.</summary>
    private static void GiveExperience(in SystemContext context, EntityHandle handle, long amount)
    {
        if (amount <= 0)
        {
            return;
        }

        context.Events?.Emit(new ExperienceAwardedEvent(handle, amount, context.Tick.Tick));
        Progression.LevelingSystem.Award(context, handle, amount);
    }

    /// <summary>Writes or stages the player respawn binding.</summary>
    private static void SchedulePlayerRespawn(
        in SystemContext context,
        World world,
        EntityHandle handle,
        long respawnAt
    )
    {
        // Decided here: a return place in another zone is reached after the map that chose it is left behind.
        var position = world.Read<Position>(handle);
        var spawnTile = position.Tile;
        MapId spawnMap = default;

        if (world.Has<PlayerProfile>(handle))
        {
            var place = ResolveReturnPlace(context, world, handle);
            spawnTile = place.Position;
            spawnMap = place.Map;
        }

        if (world.Has<Spawn>(handle))
        {
            var spawn = world.Read<Spawn>(handle);
            using var write = world.Write<Spawn>(handle);
            write.Value = spawn with { SpawnTile = spawnTile, RespawnAtTick = respawnAt, SpawnMap = spawnMap };
            return;
        }

        var structural = context.Structural;
        if (structural is null)
        {
            return;
        }

        structural.AddComponent(
            new AddComponentCommand<Spawn>(
                handle,
                new Spawn(ContentId<NpcDefinition>.Empty, spawnTile, 0, respawnAt, spawnMap)
            )
        );
    }

    /// <summary>Restores a player at a free class-start tile and clears the death ledger.</summary>
    private void RespawnPlayer(in SystemContext context, World world, EntityHandle handle, in Spawn spawn)
    {
        var position = world.Read<Position>(handle);
        var map = position.Map;
        var tile = spawn.SpawnTile;
        var facing = position.Facing;

        if (
            world.Has<PlayerProfile>(handle)
            && context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var definition)
        )
        {
            var place = DeathPenalty.RecordedPlace(context.Content.Maps, definition, spawn.SpawnMap, spawn.SpawnTile);
            map = place.Map;
            tile = place.Position;
            facing = place.Facing;
        }

        if (!TryFindRespawnTile(context, world, handle, map, tile, out tile))
        {
            DeferRespawn(world, handle, spawn);
            return;
        }

        if (IsCrossZoneRespawn(context, position.Map, map))
        {
            RequestRespawnTransfer(context, world, handle, map, tile);
            return;
        }

        var vitals = world.Read<VitalPools>(handle);
        using (var write = world.Write<VitalPools>(handle))
        {
            write.Value = vitals with { Hp = vitals.MaxHp, Mp = vitals.MaxMp };
        }

        RefillDeadlyPools(context, world, handle);

        if (world.Has<AttackState>(handle))
        {
            using var write = world.Write<AttackState>(handle);
            write.Value = write.Value with
            {
                FightUntilTick = 0,
                AggressionTick = 0,
                ProtectedUntilTick = FightRules.ProtectionEnd(context.Content.Rules.FairPlay, context.Tick),
            };
        }

        var respawned = new Position(map, tile.ToWorldCenter(), facing);
        using (var write = world.Write<Position>(handle))
        {
            write.Value = respawned;
        }

        SpatialIndexSync.Reconcile(world, context.Spatial, handle, position, respawned);

        if (world.Has<MovementState>(handle))
        {
            var movement = world.Read<MovementState>(handle);
            using var write = world.Write<MovementState>(handle);
            write.Value = new MovementState(0, MovementMode.Walk, movement.SpeedUnitsPerTick, Moving: false);
        }

        if (world.Has<PathFollow>(handle))
        {
            using var write = world.Write<PathFollow>(handle);
            write.Value = PathFollow.Empty;
        }

        var structural = context.Structural;
        structural?.RemoveComponent(new RemoveComponentCommand(handle, world.Components.Get<Spawn>().Id));

        var events = context.Events;
        if (events is null)
        {
            return;
        }

        if (position.Map != map)
        {
            events.Emit(new EntityWarpedEvent(handle, position.Map, map, tile, context.Tick.Tick));
        }

        events.Emit(new EntityRespawnedEvent(handle, tile, context.Tick.Tick));
        ImpactCues.Appeared(context, world, handle);
    }

    /// <summary>Fills every pool whose emptiness kills, so a respawned player is not left at zero for good.</summary>
    private static void RefillDeadlyPools(in SystemContext context, World world, EntityHandle handle)
    {
        if (!world.Has<CustomVitals>(handle))
        {
            return;
        }

        var pools = world.Read<CustomVitals>(handle);
        var all = context.Content.Definitions.Vitals.All;
        for (var index = 0; index < all.Length && index < CustomVitals.Capacity; index++)
        {
            if (all[index].AtZero == VitalZeroBehaviour.Die)
            {
                pools = pools.With(index, pools.Maximum(index), pools.Maximum(index));
            }
        }

        if (!pools.Equals(world.Read<CustomVitals>(handle)))
        {
            using var write = world.Write<CustomVitals>(handle);
            write.Value = pools;
        }
    }

    /// <summary>Whether the respawn target map belongs to a different zone than the corpse's map.</summary>
    private static bool IsCrossZoneRespawn(in SystemContext context, MapId fromMap, MapId toMap)
    {
        if (fromMap == toMap)
        {
            return false;
        }

        if (
            !context.Content.Maps.TryGet(fromMap, out var source) || !context.Content.Maps.TryGet(toMap, out var target)
        )
        {
            return false;
        }

        return !source.Definition.SharesZoneWith(target.Definition);
    }

    /// <summary>
    /// Requests the host move a dead player to the map of its respawn zone, without moving it inside this
    /// zone's world. The target zone's death system completes the respawn when the character arrives.
    /// </summary>
    private static void RequestRespawnTransfer(
        in SystemContext context,
        World world,
        EntityHandle handle,
        MapId map,
        TilePosition tile
    )
    {
        if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
        {
            return;
        }

        if (!context.Content.Maps.TryGet(map, out var target))
        {
            return;
        }

        var transfer = new ZoneTransfer(target.Definition.Zone, map, tile, TransferState.Requested);
        if (world.Has<ZoneTransfer>(handle))
        {
            using var write = world.Write<ZoneTransfer>(handle);
            write.Value = transfer;
            return;
        }

        context.Structural?.AddComponent(new AddComponentCommand<ZoneTransfer>(handle, transfer));
    }

    private static WarpTarget ResolveReturnPlace(in SystemContext context, World world, EntityHandle handle)
    {
        var position = world.Read<Position>(handle);
        if (!context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var definition))
        {
            return new WarpTarget(default, position.Tile, position.Facing);
        }

        var deathMap = DeathMap(context, world, handle);
        if (deathMap?.Death.Respawn is { } forced)
        {
            return forced;
        }

        if (
            RespawnPlace.TryGet(world, handle, out var boundMap, out var boundTile)
            && context.Content.Maps.TryGet(boundMap, out var target)
            && target.Definition.Contains(boundTile)
            && target.Definition.Copy.IsShared
        )
        {
            return new WarpTarget(boundMap, boundTile, definition.StartDirection);
        }

        return DeathPenalty.ReturnPlace(deathMap, definition);
    }

    /// <summary>Finds a free respawn tile: the preferred one, then the fixed cardinal neighbours.</summary>
    private bool TryFindRespawnTile(
        in SystemContext context,
        World world,
        EntityHandle handle,
        MapId map,
        TilePosition preferred,
        out TilePosition tile
    )
    {
        var collision = GetCollision(context);

        if (!collision.IsBlocked(map, preferred, handle) && !IsBlockedByEvent(context, world, handle, map, preferred))
        {
            tile = preferred;
            return true;
        }

        for (var index = 0; index < 4; index++)
        {
            var delta = CardinalAt(index).Delta();
            var x = (long)preferred.X + delta.X;
            var y = (long)preferred.Y + delta.Y;

            if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
            {
                continue;
            }

            var candidate = new TilePosition((int)x, (int)y);
            if (
                !collision.IsBlocked(map, candidate, handle)
                && !IsBlockedByEvent(context, world, handle, map, candidate)
            )
            {
                tile = candidate;
                return true;
            }
        }

        tile = preferred;
        return false;
    }

    private static bool IsBlockedByEvent(
        in SystemContext context,
        World world,
        EntityHandle handle,
        MapId map,
        TilePosition tile
    )
    {
        if (
            !world.Components.TryGet<EventViews>(out _)
            || !world.Has<EventViews>(handle)
            || !context.Content.Maps.TryGet(map, out var content)
        )
        {
            return false;
        }

        var views = world.Read<EventViews>(handle);
        if (views.Map != map)
        {
            return false;
        }

        for (var index = 0; index < views.Count; index++)
        {
            var seen = views[index];
            if (seen.Placement >= content.Definition.Events.Length)
            {
                continue;
            }

            var placement = content.Definition.Events[seen.Placement];
            if (
                tile.X >= placement.Position.X
                && tile.X < placement.Position.X + placement.Width
                && tile.Y >= placement.Position.Y
                && tile.Y < placement.Position.Y + placement.Height
                && context.Content.Definitions.Events.TryGet(placement.Event, out var definition)
                && seen.Page < definition.Pages.Length
                && definition.Pages[seen.Page].Blocks
            )
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets the cardinal direction at a fixed index: up, right, down, left.</summary>
    private static Direction CardinalAt(int index) =>
        index switch
        {
            0 => Direction.Up,
            1 => Direction.Right,
            2 => Direction.Down,
            _ => Direction.Left,
        };

    /// <summary>Keeps the death ledger and retries the respawn on the next tick.</summary>
    private static void DeferRespawn(World world, EntityHandle handle, in Spawn spawn)
    {
        if (!world.Has<Spawn>(handle))
        {
            return;
        }

        var next = spawn.RespawnAtTick == long.MaxValue ? long.MaxValue : spawn.RespawnAtTick + 1;
        using var write = world.Write<Spawn>(handle);
        write.Value = spawn with { RespawnAtTick = next };
    }

    /// <summary>Gets the collision view for the pinned content snapshot, rebuilding it only when the inputs change.</summary>
    private MapCatalogCollision GetCollision(in SystemContext context)
    {
        if (
            _collision is null
            || !ReferenceEquals(_collisionContent, context.Content)
            || !ReferenceEquals(_collisionSpatial, context.Spatial)
        )
        {
            _collisionContent = context.Content;
            _collisionSpatial = context.Spatial;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        return _collision;
    }

    /// <summary>Finds the last live attacker credited with the killing blow.</summary>
    private static EntityHandle? FindKiller(World world, EntityHandle victim, ReadOnlySpan<DamageDealtEvent> damage)
    {
        for (var i = damage.Length - 1; i >= 0; i--)
        {
            var hit = damage[i];
            if (hit.Victim != victim || hit.Attacker == victim || hit.Amount <= 0 || hit.Outcome == HitOutcome.Heal)
            {
                continue;
            }

            var credit = hit.Credit ?? FightRules.Credit(world, hit.Attacker);
            if (!world.Entities.IsAlive(credit))
            {
                continue;
            }

            return credit;
        }

        return null;
    }

    /// <summary>Computes a respawn tick from a delay in seconds, never scheduling it for the death tick.</summary>
    private static long RespawnTick(long tick, int seconds, int hertz)
    {
        var delay = (long)Math.Max(seconds, 0) * hertz;
        return DelayTicks(tick, delay);
    }

    /// <summary>Adds a tick delay without overflowing or scheduling the transition in the current tick.</summary>
    private static long DelayTicks(long tick, long delay)
    {
        var at = tick > long.MaxValue - delay ? long.MaxValue : tick + delay;
        return at <= tick ? tick + 1 : at;
    }
}
