using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Determinism;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.GroundItems;

/// <summary>
/// The authoritative ground-item lifecycle of a zone: dropping, pickup, loot, and expiry.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.GlobalDomain"/>. It consumes the
/// <see cref="DropItem"/> and <see cref="PickUpItem"/> requests left in the command
/// buffer, rolls the loot of every <see cref="EntityDiedEvent"/> the post-simulation phase emitted, and
/// expires the stacks whose <see cref="GroundItem.DespawnTick"/> has arrived. Running after
/// <see cref="Death.DeathSystem"/> lets one system own every stack that enters or leaves the ground in a
/// tick, and it keeps the inventory write out of the simulation phase that already resolved item use.
/// </para>
/// <para>
/// A drop debits the addressed stack and creates the ground entity before the single inventory write is
/// observed, so the items are never in both places or in neither. A pickup validates the target, the
/// one-tile range, the item definition, and the stack room before it touches either side; a rejected
/// pickup therefore leaves the ground stack and the inventory exactly as they were. A ground handle that
/// another pickup or the expiry sweep already staged this tick is rejected as
/// <see cref="CommandRejectionReason.UnknownTarget"/>, so two commands naming the same stack credit exactly
/// one inventory write and produce exactly one despawn. The ground entity is destroyed through the
/// structural command buffer, and it is unindexed at staging so
/// <c>ZoneSpatialIndex.Validate</c> never sees a dead entry.
/// </para>
/// <para>
/// Loot uses the named <see cref="RandomStream.Loot"/> stream: the per-mille chance is scaled by
/// <see cref="LootRules.GlobalChanceMultiplierPerMille"/>, and the amount is drawn
/// inclusively between the authored minimum and maximum, so no result is off by one and no roll is shared
/// with another subsystem.
/// </para>
/// <para>
/// A ground-item entity is created through the world's structural create API at one call site, outside
/// any query, because <see cref="ItemDroppedEvent"/> must carry the handle in the same tick while the
/// structural command buffer only applies at the phase boundary. The entity is indexed as non-collidable
/// immediately. The system draws no wall clock, uses no LINQ, and keeps no authoritative world state in a
/// field; the only field map remembers which player dropped a tracked ground stack so a pickup can pass
/// the owner to the durability seam, and it is cleared when the stack is destroyed.
/// </para>
/// </remarks>
[System(
    Name = "rpg.ground_items",
    Phase = SystemPhase.GlobalDomain,
    Reads = [
        typeof(Position),
        typeof(GroundItem),
        typeof(VitalPools),
        typeof(NpcState),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(PlayerProfile),
        typeof(NpcMind),
        typeof(SummonState),
    ],
    Writes = [typeof(InventoryState), typeof(GroundItem), typeof(Position)],
    Cadence = 1
)]
public sealed class GroundItemSystem : ISystem
{
    /// <summary>The default lifetime of a ground stack in ticks: five minutes at 30 Hz.</summary>
    public const int DefaultDespawnTicks = 5 * 60 * TickRate.DefaultHertz;

    /// <summary>The Chebyshev tile range within which an actor may pick a stack up.</summary>
    public const int PickupRangeTiles = 1;

    /// <summary>The per-mille denominator used by loot rolls.</summary>
    public const int PerMille = 1000;

    private readonly IInventoryReservationQuery? _reservations;
    private readonly IItemCustodyJournal? _custody;
    private readonly IItemHistoryJournal? _history;
    private readonly IPartyQuery? _parties;
    private readonly VariableStore? _variables;
    private readonly IGameDay? _day;
    private readonly List<LootResult> _rolled = [];
    private readonly int _despawnTicks;
    private readonly List<EntityHandle> _removing = [];
    private readonly Dictionary<EntityKey, OwnedDrop> _owners = [];
    private readonly HashSet<EntityKey> _loot = [];

    // Boss loot is one player's alone, not the party's.
    private readonly HashSet<EntityKey> _personal = [];
    private readonly List<EntityHandle> _helpers = [];
    private readonly Dictionary<EntityKey, int> _held = [];

    /// <summary>Initializes the ground-item system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam, or <see langword="null"/> when W4-J is not merged. The composition root
    /// must inject the same instance into the inventory, equipment, shop, and ground-item systems.
    /// </param>
    /// <param name="despawnTicks">
    /// The lifetime of a newly created stack in ticks. Zero or a negative value means the stack never
    /// expires.
    /// </param>
    /// <param name="custody">
    /// The durability seam that records a drop and pairs a pickup between
    /// two characters, or <see langword="null"/> for an ephemeral host with no durable item custody.
    /// </param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    /// <param name="parties">The party query that lets party members share loot ownership, or <see langword="null"/>.</param>
    /// <param name="variables">The variables loot conditions read, or <see langword="null"/> when the game has none.</param>
    /// <param name="day">Which real day it is, for boss loot; without it a boss pays on every kill.</param>
    public GroundItemSystem(
        IInventoryReservationQuery? reservations = null,
        int despawnTicks = DefaultDespawnTicks,
        IItemCustodyJournal? custody = null,
        IItemHistoryJournal? history = null,
        IPartyQuery? parties = null,
        VariableStore? variables = null,
        IGameDay? day = null
    )
    {
        _reservations = reservations;
        _despawnTicks = despawnTicks;
        _custody = custody;
        _history = history;
        _parties = parties;
        _variables = variables;
        _day = day;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        _removing.Clear();

        var spawnIndex = 0;
        var world = context.World;
        var tick = context.Tick.Tick.Value;

        if (context.Commands is { } commands)
        {
            var drops = commands.Get<PlayerCommand<DropItem>>();
            for (var index = 0; index < drops.Length; index++)
            {
                Drop(context, world, drops[index], tick, ref spawnIndex);
            }

            var pickups = commands.Get<PlayerCommand<PickUpItem>>();
            for (var index = 0; index < pickups.Length; index++)
            {
                Pickup(context, world, pickups[index], tick);
            }
        }

        SpawnLoot(context, world, tick, ref spawnIndex);
        Expire(context, world, tick);
    }

    /// <summary>Debits one inventory stack and creates its ground entity in the same call.</summary>
    private void Drop(
        in SystemContext context,
        World world,
        in PlayerCommand<DropItem> command,
        long tick,
        ref int spawnIndex
    )
    {
        if (!TryGetActor(world, command.Actor, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor) || !world.Has<Position>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (
            world.Has<PlayerProfile>(command.Actor)
            && StaffCharacterFlags.HasCannotTradeOrDrop(world.Read<PlayerProfile>(command.Actor).StaffFlags)
        )
        {
            context.Events?.Emit(
                new CommandRejectedEvent(
                    command.Actor,
                    command.Sequence,
                    CommandRejectionReason.Custom,
                    context.Tick.Tick,
                    RefusalText.From("ui.refusal.staff_no_drop")
                )
            );
            return;
        }

        if ((uint)command.Command.InventorySlot >= InventoryState.Capacity || command.Command.Amount <= 0)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.OutOfRange);
            return;
        }

        var inventory = world.Read<InventoryState>(command.Actor);
        var stack = inventory.GetSlot(command.Command.InventorySlot);
        if (stack.IsEmpty || stack.Amount < command.Command.Amount)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!context.Content.Definitions.Items.TryGet(stack.Item, out var definition))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var owner = world.Entities.Key(command.Actor);
        var reserved = InventoryOperations.IsReserved(_reservations, owner, command.Command.InventorySlot);

        if (
            InventoryOperations.TryRemoveAt(
                inventory,
                command.Command.InventorySlot,
                command.Command.Amount,
                reserved,
                out var updated
            ) != InventoryFailure.None
        )
        {
            Reject(
                context,
                command.Actor,
                command.Sequence,
                reserved ? CommandRejectionReason.ReservationConflict : CommandRejectionReason.InvalidState
            );
            return;
        }

        var position = world.Read<Position>(command.Actor);
        var groundKey = GroundKey(context, spawnIndex);

        if (_custody is not null)
        {
            var drop = new ItemDropCustody(
                context.Random.Zone,
                groundKey,
                owner,
                command.Command.InventorySlot,
                stack.Item,
                command.Command.Amount,
                context.Tick.Tick,
                updated
            )
            {
                OwnerEquipment = world.Has<EquipmentState>(command.Actor)
                    ? world.Read<EquipmentState>(command.Actor)
                    : null,
                MaxStack = definition.MaxStack > 0 ? definition.MaxStack : int.MaxValue,
            };

            if (!_custody.TryRecordDrop(in drop))
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                return;
            }
        }

        using (var write = world.Write<InventoryState>(command.Actor))
        {
            write.Value = updated;
        }

        var dropOwnerSeconds = context.Content.Rules.FairPlay.DropOwnerSeconds;
        var dropOwner = dropOwnerSeconds > 0 ? owner : default;
        var dropOwnedUntil =
            dropOwnerSeconds > 0 ? DelayTicks(tick, (long)dropOwnerSeconds * context.Tick.Rate.Hertz) : 0;
        var ground = Spawn(
            context,
            world,
            groundKey,
            stack.Item,
            command.Command.Amount,
            position.Map,
            position.Tile,
            position.Floor,
            tick,
            dropOwner,
            dropOwnedUntil,
            ref spawnIndex
        );
        _owners[groundKey] = new OwnedDrop(owner, command.Actor);
        ItemHistoryFacts.Record(
            in context,
            _history,
            owner,
            ItemHistoryKind.Moved,
            ItemHistoryReason.Drop,
            stack.Item,
            command.Command.Amount,
            ItemHistoryFacts.Total(inventory, stack.Item),
            ItemHistoryFacts.Total(updated, stack.Item),
            groundKey: groundKey
        );

        context.Events?.Emit(new ItemDroppedEvent(command.Actor, ground, context.Tick.Tick));
    }

    /// <summary>Moves a ground stack into the actor's inventory, or leaves both sides unchanged.</summary>
    private void Pickup(in SystemContext context, World world, in PlayerCommand<PickUpItem> command, long tick)
    {
        if (!TryGetActor(world, command.Actor, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor) || !world.Has<Position>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (
            !world.Entities.IsAlive(command.Command.GroundItem)
            || !world.Has<GroundItem>(command.Command.GroundItem)
            || !world.Has<Position>(command.Command.GroundItem)
        )
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.UnknownTarget);
            return;
        }

        var item = OwnOnSameTile(world, command.Actor, command.Command.GroundItem, tick);
        var actorPosition = world.Read<Position>(command.Actor);
        var groundPosition = world.Read<Position>(command.Command.GroundItem);

        if (
            actorPosition.Map != groundPosition.Map
            || !Floors.Meet(context.Content.Maps, actorPosition, groundPosition)
            || ChebyshevDistance(actorPosition.Tile, groundPosition.Tile) > PickupRangeTiles
        )
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.OutOfRangeTarget);
            return;
        }

        if (IsStaged(item))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.UnknownTarget);
            return;
        }

        var ground = world.Read<GroundItem>(item);
        if (!context.Content.Definitions.Items.TryGet(ground.Item, out _) || ground.Amount <= 0)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var owner = world.Entities.Key(command.Actor);
        if (!MayTake(ground, world.Entities.Key(item), owner, tick))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.NotYourLoot);
            return;
        }

        var groundKey = world.Entities.Key(item);
        var beforeInventory = world.Read<InventoryState>(command.Actor);
        var hadOwner = _owners.TryGetValue(groundKey, out var dropOwner);
        var fromLoot = _loot.Contains(groundKey);
        var failure = InventoryOperations.TryAdd(
            context.Content,
            beforeInventory,
            ground.Item,
            ground.Amount,
            _reservations,
            owner,
            out var updated
        );

        if (failure != InventoryFailure.None)
        {
            Reject(context, command.Actor, command.Sequence, MapFailure(failure));
            return;
        }

        if (_custody is not null)
        {
            var pickup = new ItemPickupCustody(context.Random.Zone, groundKey, owner, context.Tick.Tick, updated)
            {
                ActorEquipment = world.Has<EquipmentState>(command.Actor)
                    ? world.Read<EquipmentState>(command.Actor)
                    : null,
            };

            if (
                _owners.TryGetValue(groundKey, out var owned)
                && world.Entities.IsAlive(owned.Handle)
                && world.Entities.Key(owned.Handle).Equals(owned.Key)
                && world.Has<InventoryState>(owned.Handle)
            )
            {
                pickup = pickup with
                {
                    Owner = owned.Key,
                    OwnerInventory = world.Read<InventoryState>(owned.Handle),
                    OwnerEquipment = world.Has<EquipmentState>(owned.Handle)
                        ? world.Read<EquipmentState>(owned.Handle)
                        : null,
                    HasOwnerState = true,
                };
            }

            if (!_custody.TryRecordPickup(in pickup))
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                return;
            }

            _owners.Remove(groundKey);
        }

        using (var write = world.Write<InventoryState>(command.Actor))
        {
            write.Value = updated;
        }

        if (hadOwner)
        {
            ItemHistoryFacts.Record(
                in context,
                _history,
                owner,
                ItemHistoryKind.Moved,
                ItemHistoryReason.Pickup,
                ground.Item,
                ground.Amount,
                ItemHistoryFacts.Total(beforeInventory, ground.Item),
                ItemHistoryFacts.Total(updated, ground.Item),
                other: dropOwner.Key,
                groundKey: groundKey
            );
        }
        else
        {
            ItemHistoryFacts.Record(
                in context,
                _history,
                owner,
                ItemHistoryKind.Created,
                fromLoot ? ItemHistoryReason.Kill : ItemHistoryReason.Pickup,
                ground.Item,
                ground.Amount,
                ItemHistoryFacts.Total(beforeInventory, ground.Item),
                ItemHistoryFacts.Total(updated, ground.Item),
                groundKey: groundKey
            );
        }

        DestroyStage(context, world, item);
        context.Events?.Emit(new ItemPickedUpEvent(command.Actor, item, context.Tick.Tick));
    }

    /// <summary>Rolls the loot table of every NPC death the previous phase reported.</summary>
    private void SpawnLoot(in SystemContext context, World world, long tick, ref int spawnIndex)
    {
        var events = context.Events;
        if (events is null)
        {
            return;
        }

        var deaths = events.Read<EntityDiedEvent>();
        if (deaths.IsEmpty)
        {
            return;
        }

        var random = context.Random.For(context.Tick.Tick, RandomStream.Loot);
        var multiplier = Math.Max(context.Content.Rules.Loot.GlobalChanceMultiplierPerMille, 0);

        for (var index = 0; index < deaths.Length; index++)
        {
            var death = deaths[index];
            if (
                !world.Entities.IsAlive(death.Entity)
                || !world.Has<NpcState>(death.Entity)
                || !world.Has<Position>(death.Entity)
                || !world.Has<VitalPools>(death.Entity)
                || !world.Read<VitalPools>(death.Entity).IsDead
                || IsDuplicateDeath(deaths, index, death.Entity)
            )
            {
                continue;
            }

            // What NPCs kill among themselves leaves nothing, or a guard would farm loot for anyone.
            if (death.Killer is { } last && world.Entities.IsAlive(last) && world.Has<NpcState>(last))
            {
                continue;
            }

            var npc = world.Read<NpcState>(death.Entity);
            if (
                npc.SpawnIndex == NpcKit.HelperSpawnIndex
                || npc.SpawnIndex == SummonState.SpawnIndex
                || (world.Components.TryGet<SummonState>(out _) && world.Has<SummonState>(death.Entity))
                || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition)
            )
            {
                continue;
            }

            var position = world.Read<Position>(death.Entity);
            var lootOwner = default(EntityKey);
            var lootOwnedUntil = 0L;
            var lootOwnerSeconds = context.Content.Rules.FairPlay.LootOwnerSeconds;
            if (
                lootOwnerSeconds > 0
                && death.Killer is { } killer
                && world.Entities.IsAlive(killer)
                && world.Has<PlayerProfile>(killer)
            )
            {
                lootOwner = world.Entities.Key(killer);
                lootOwnedUntil = DelayTicks(tick, (long)lootOwnerSeconds * context.Tick.Rate.Hertz);
            }

            if (definition.Boss)
            {
                CollectHelpers(world, death.Entity, death.Killer, position.Map);
                foreach (var helper in _helpers)
                {
                    if (!definition.LootEveryKill && PaidToday(context, world, death.Entity, helper, definition))
                    {
                        continue;
                    }

                    // An empty roll does not use up the day.
                    if (
                        DropLoot(
                            context,
                            world,
                            definition,
                            ref random,
                            multiplier,
                            helper,
                            index,
                            position,
                            tick,
                            world.Entities.Key(helper),
                            personal: true,
                            ownedUntil: 0,
                            ref spawnIndex
                        ) && !definition.LootEveryKill
                    )
                    {
                        MarkPaid(world, helper, definition);
                    }
                }

                continue;
            }

            DropLoot(
                context,
                world,
                definition,
                ref random,
                multiplier,
                death.Killer,
                index,
                position,
                tick,
                lootOwner,
                personal: false,
                lootOwnedUntil,
                ref spawnIndex
            );
        }
    }

    /// <summary>Rolls a loot table for one player and lays the result where the NPC fell.</summary>
    private bool DropLoot(
        in SystemContext context,
        World world,
        NpcDefinition definition,
        ref DeterministicRandom random,
        int multiplier,
        EntityHandle? looter,
        int death,
        in Position position,
        long tick,
        EntityKey owner,
        bool personal,
        long ownedUntil,
        ref int spawnIndex
    )
    {
        _rolled.Clear();
        var content = context.Content;
        var timing = context.Tick;
        var player = looter is { } named && world.Entities.IsAlive(named) ? named : EntityHandle.None;
        var chances = player.IsNone ? default : ConditionRandom.For(context, player, (uint)death);
        var draws = 0UL;
        LootRoller.Roll(
            definition,
            content.Definitions.LootTables,
            ref random,
            multiplier,
            conditions =>
                !player.IsNone
                && ConditionEvaluator
                    .EvaluateAll(
                        new ConditionContext(
                            world,
                            content,
                            player,
                            variables: _variables,
                            parties: _parties,
                            // Each entry rolls its own chance; one generator passed by value would repeat.
                            random: chances.Fork(++draws),
                            tick: timing,
                            day: _day
                        ),
                        conditions
                    )
                    .Passed,
            _rolled
        );

        var dropped = false;
        foreach (var drop in _rolled)
        {
            if (!content.Definitions.Items.TryGet(drop.Item, out _))
            {
                continue;
            }

            var lootKey = GroundKey(context, spawnIndex);
            var despawn = DespawnTick(context, tick);
            Spawn(
                context,
                world,
                lootKey,
                drop.Item,
                drop.Amount,
                position.Map,
                position.Tile,
                position.Floor,
                tick,
                owner,
                // Personal loot stays its player's for as long as it lies there.
                personal ? (despawn > 0 ? despawn : long.MaxValue) : ownedUntil,
                ref spawnIndex
            );
            _loot.Add(lootKey);
            if (personal)
            {
                _personal.Add(lootKey);
            }

            dropped = true;
        }

        return dropped;
    }

    private static bool IsMember(in PartyView party, EntityKey key)
    {
        for (var member = 0; member < party.MemberCount; member++)
        {
            if (party.MemberAt(member).Equals(key))
            {
                return true;
            }
        }

        return false;
    }

    // Once a day, remembered with the character like a finished daily quest.
    private bool PaidToday(
        in SystemContext context,
        World world,
        EntityHandle boss,
        EntityHandle player,
        NpcDefinition definition
    )
    {
        var owner = world.Entities.Key(player);
        if (
            _variables is null
            || _day is null
            || _variables.GetNumber(VariableScope.Character, owner.Value, PaidKey(definition)) != _day.Today
        )
        {
            return false;
        }

        var text = context.Content.Localization.TryGet(new LocalizationKey("rpg.boss.paid"), out var said)
            ? said
            : "You already got this boss's loot today.";
        context.Events?.Emit(
            new ChatMessageEvent(boss, ChatChannel.System, FixedString256.From(text), context.Tick.Tick, owner)
        );
        return true;
    }

    private void MarkPaid(World world, EntityHandle player, NpcDefinition definition)
    {
        if (_variables is not null && _day is not null)
        {
            _variables.SetNumber(
                VariableScope.Character,
                world.Entities.Key(player).Value,
                PaidKey(definition),
                _day.Today
            );
        }
    }

    private static string PaidKey(NpcDefinition definition) => $"boss.{definition.Id.Value:N}";

    // Who helped: every player on the map who hurt it, and their party members there, such as a healer.
    private void CollectHelpers(World world, EntityHandle boss, EntityHandle? killer, MapId map)
    {
        _helpers.Clear();
        if (killer is { } last && world.Entities.IsAlive(last))
        {
            Add(last);
        }

        if (!world.Has<NpcMind>(boss))
        {
            return;
        }

        foreach (var harmer in world.Read<NpcMind>(boss).Harmers)
        {
            PartyView party = default;
            var inParty = _parties is not null && _parties.TryGetParty(harmer, out party);
            foreach (var other in world.Query<PlayerProfile, Position>())
            {
                var key = world.Entities.Key(other);
                if (key.Equals(harmer) || (inParty && IsMember(party, key)))
                {
                    Add(other);
                }
            }
        }

        void Add(EntityHandle player)
        {
            if (
                !_helpers.Contains(player)
                && world.Has<PlayerProfile>(player)
                && world.Has<Position>(player)
                && world.Read<Position>(player).Map == map
            )
            {
                _helpers.Add(player);
            }
        }
    }

    /// <summary>Determines whether an earlier death fact in the same span names the same victim.</summary>
    private static bool IsDuplicateDeath(ReadOnlySpan<EntityDiedEvent> deaths, int current, EntityHandle victim)
    {
        for (var index = 0; index < current; index++)
        {
            if (deaths[index].Entity == victim)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether the handle is already scheduled for destruction this tick.</summary>
    private bool IsStaged(EntityHandle handle)
    {
        for (var index = 0; index < _removing.Count; index++)
        {
            if (_removing[index] == handle)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Stages the destruction of every stack whose despawn tick has arrived.</summary>
    private void Expire(in SystemContext context, World world, long tick)
    {
        foreach (var handle in world.Query<GroundItem>())
        {
            if (world.Read<GroundItem>(handle).IsExpiredAt(tick))
            {
                DestroyStage(context, world, handle);
            }
        }
    }

    /// <summary>Creates one ground stack and indexes it as non-collidable, enforcing the zone cap first.</summary>
    private EntityHandle Spawn(
        in SystemContext context,
        World world,
        EntityKey key,
        ContentId<ItemDefinition> item,
        int amount,
        MapId map,
        TilePosition tile,
        int floor,
        long tick,
        EntityKey owner,
        long ownedUntilTick,
        ref int spawnIndex
    )
    {
        EnforceCap(context, world);
        spawnIndex++;

        var handle = world.Create(key);
        var position = new Position(map, tile.ToWorldCenter(), Direction.Down, floor);

        world.Add(handle, position);
        world.Add(handle, new GroundItem(item, amount, DespawnTick(context, tick), owner, ownedUntilTick));
        context.Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    // Loot of several players lies on one tile and a player cannot tell the stacks apart, so reaching for
    // someone else's personal stack takes the one's own that lies with it.
    private EntityHandle OwnOnSameTile(World world, EntityHandle actor, EntityHandle wanted, long tick)
    {
        var key = world.Entities.Key(actor);
        if (
            !_personal.Contains(world.Entities.Key(wanted))
            || world.Read<GroundItem>(wanted).Owner.Equals(key)
            || !world.Read<GroundItem>(wanted).HasOwnerAt(tick)
        )
        {
            return wanted;
        }

        var at = world.Read<Position>(wanted);
        foreach (var other in world.Query<GroundItem, Position>())
        {
            var position = world.Read<Position>(other);
            if (
                position.Map == at.Map
                && position.Tile == at.Tile
                && position.Floor == at.Floor
                && world.Read<GroundItem>(other).Owner.Equals(key)
                && _personal.Contains(world.Entities.Key(other))
                && !IsStaged(other)
            )
            {
                return other;
            }
        }

        return wanted;
    }

    /// <summary>Whether an actor is allowed to pick up a ground stack at the running tick.</summary>
    private bool MayTake(in GroundItem ground, EntityKey key, EntityKey actor, long tick)
    {
        if (!ground.HasOwnerAt(tick) || ground.Owner.Equals(actor))
        {
            return true;
        }

        if (_personal.Contains(key) || _parties is null || !_parties.TryGetParty(ground.Owner, out var party))
        {
            return false;
        }

        for (var index = 0; index < party.MemberCount; index++)
        {
            if (party.MemberAt(index).Equals(actor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Evicts the cheapest oldest stacks when a zone reaches its ground-item limit.</summary>
    private void EnforceCap(in SystemContext context, World world)
    {
        var limit = context.Content.Rules.FairPlay.MaxGroundItems;
        if (limit <= 0)
        {
            return;
        }

        var active = 0;
        foreach (var handle in world.Query<GroundItem>())
        {
            if (!IsStaged(handle))
            {
                active++;
            }
        }

        while (active >= limit)
        {
            // The largest holder gives way first, so flooding the ground only clears one's own stacks.
            _held.Clear();
            foreach (var handle in world.Query<GroundItem>())
            {
                if (!IsStaged(handle))
                {
                    var holder = HolderOf(world, handle);
                    _held[holder] = _held.GetValueOrDefault(holder) + 1;
                }
            }

            var victim = EntityHandle.None;
            var victimHeld = 0;
            var victimValue = long.MaxValue;
            var victimDespawn = long.MaxValue;

            foreach (var handle in world.Query<GroundItem>())
            {
                if (IsStaged(handle))
                {
                    continue;
                }

                var item = world.Read<GroundItem>(handle);
                var price = context.Content.Definitions.Items.TryGet(item.Item, out var definition)
                    ? Math.Max(definition.Price, 0)
                    : 0;
                var held = _held[HolderOf(world, handle)];
                var value = (long)price * Math.Max(item.Amount, 0);
                var despawn = item.DespawnTick > 0 ? item.DespawnTick : long.MaxValue;

                if (
                    victim.IsNone
                    || held > victimHeld
                    || (held == victimHeld && value < victimValue)
                    || (held == victimHeld && value == victimValue && despawn < victimDespawn)
                    || (
                        held == victimHeld
                        && value == victimValue
                        && despawn == victimDespawn
                        && handle.Index < victim.Index
                    )
                )
                {
                    victim = handle;
                    victimHeld = held;
                    victimValue = value;
                    victimDespawn = despawn;
                }
            }

            if (victim.IsNone)
            {
                break;
            }

            DestroyStage(context, world, victim);
            active--;
        }
    }

    /// <summary>Who dropped or earned a stack, or empty when nobody did.</summary>
    private EntityKey HolderOf(World world, EntityHandle handle) =>
        _owners.TryGetValue(world.Entities.Key(handle), out var dropped)
            ? dropped.Key
            : world.Read<GroundItem>(handle).Owner;

    /// <summary>Computes the deterministic durable key of the next ground stack.</summary>
    private static EntityKey GroundKey(in SystemContext context, int spawnIndex) =>
        DeterministicEntityKeys.ForGroundItem(
            context.Tick.WorldSeed,
            context.Random.Zone,
            context.Tick.Tick,
            spawnIndex
        );

    /// <summary>Computes the inclusive despawn tick, or zero for a stack that never expires.</summary>
    private long DespawnTick(in SystemContext context, long tick)
    {
        var lifetime =
            _despawnTicks == DefaultDespawnTicks
                ? (long)context.Content.Rules.FairPlay.GroundSeconds * context.Tick.Rate.Hertz
                : _despawnTicks;
        if (lifetime <= 0)
        {
            return 0;
        }

        return DelayTicks(tick, lifetime);
    }

    /// <summary>Adds a tick delay without overflowing.</summary>
    private static long DelayTicks(long tick, long delay) =>
        tick > long.MaxValue - delay ? long.MaxValue : tick + delay;

    /// <summary>Stages one destruction once per tick and unindexes the entity immediately.</summary>
    private void DestroyStage(in SystemContext context, World world, EntityHandle handle)
    {
        for (var index = 0; index < _removing.Count; index++)
        {
            if (_removing[index] == handle)
            {
                return;
            }
        }

        _removing.Add(handle);

        if (world.Entities.IsAlive(handle) && world.Has<GroundItem>(handle))
        {
            var groundKey = world.Entities.Key(handle);
            _owners.Remove(groundKey);
            _loot.Remove(groundKey);
            _personal.Remove(groundKey);
            _custody?.DiscardGround(context.Random.Zone, groundKey);
        }

        if (world.Has<Position>(handle))
        {
            var position = world.Read<Position>(handle);
            if (SpatialIndexSync.IsIndexed(context.Spatial, handle, position.Map, position.Tile))
            {
                context.Spatial.Remove(handle);
            }
        }

        var structural = context.Structural;
        if (structural is not null)
        {
            structural.Destroy(new DestroyEntityCommand(handle));
            return;
        }

        _ = world.Destroy(handle);
    }

    /// <summary>Validates that the actor is alive and placed.</summary>
    private static bool TryGetActor(World world, EntityHandle actor, out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead)
        {
            return false;
        }

        if (!world.Has<PlayerProfile>(actor))
        {
            reason = CommandRejectionReason.Unauthorized;
            return false;
        }

        return true;
    }

    /// <summary>Maps an inventory failure onto the stable client reason.</summary>
    private static CommandRejectionReason MapFailure(InventoryFailure failure) =>
        failure switch
        {
            InventoryFailure.InventoryFull => CommandRejectionReason.InventoryFull,
            InventoryFailure.ReservationConflict => CommandRejectionReason.ReservationConflict,
            InventoryFailure.NotEnoughItems => CommandRejectionReason.InvalidState,
            InventoryFailure.UnknownItem => CommandRejectionReason.InvalidState,
            InventoryFailure.InvalidAmount => CommandRejectionReason.OutOfRange,
            _ => CommandRejectionReason.InvalidState,
        };

    /// <summary>Computes the Chebyshev tile distance without overflowing.</summary>
    private static long ChebyshevDistance(TilePosition left, TilePosition right)
    {
        var dx = Math.Abs((long)left.X - right.X);
        var dy = Math.Abs((long)left.Y - right.Y);
        return Math.Max(dx, dy);
    }

    /// <summary>The durable owner and zone-local handle of a drop, kept until the stack is destroyed.</summary>
    private readonly record struct OwnedDrop(EntityKey Key, EntityHandle Handle);

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
