using System.Globalization;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Testing.Scenarios;

/// <summary>Creates the player entity described by a <see cref="PlayerSpawn"/>.</summary>
internal sealed class SpawnPlayerAction : ScenarioAction
{
    private readonly PlayerSpawn _spawn;

    /// <summary>Initializes the action.</summary>
    internal SpawnPlayerAction(Tick tick, PlayerSpawn spawn)
        : base(tick)
    {
        _spawn = spawn;
    }

    /// <inheritdoc />
    public override string Describe() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"spawn-player key={_spawn.Key.Value} map={_spawn.Map.Value} tile={_spawn.Tile.X},{_spawn.Tile.Y} name={_spawn.Name} class={_spawn.Class.Value} hp={_spawn.Hp} mp={_spawn.Mp} maxHp={_spawn.MaxHp} maxMp={_spawn.MaxMp} level={_spawn.Level} experience={_spawn.Experience} inventory={Occupied(_spawn.Inventory.Slots)} equipment={Occupied(_spawn.Equipment.Slots)} hotbar={_spawn.Hotbar.UsedSlotCount}"
        );

    /// <inheritdoc />
    internal override void Apply(HarnessWorld world) => world.SpawnPlayer(_spawn);

    /// <summary>Counts the occupied slots of a stack collection.</summary>
    private static int Occupied(ReadOnlySpan<ItemStack> slots)
    {
        var count = 0;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty)
            {
                count++;
            }
        }

        return count;
    }
}

/// <summary>Creates the non-player character entity described by an <see cref="NpcSpawn"/>.</summary>
internal sealed class SpawnNpcAction : ScenarioAction
{
    private readonly NpcSpawn _spawn;

    /// <summary>Initializes the action.</summary>
    internal SpawnNpcAction(Tick tick, NpcSpawn spawn)
        : base(tick)
    {
        _spawn = spawn;
    }

    /// <inheritdoc />
    public override string Describe() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"spawn-npc key={_spawn.Key.Value} map={_spawn.Map.Value} tile={_spawn.Tile.X},{_spawn.Tile.Y} definition={_spawn.Definition.Value} hp={_spawn.Hp} maxHp={_spawn.MaxHp} respawn={_spawn.RespawnSeconds}"
        );

    /// <inheritdoc />
    internal override void Apply(HarnessWorld world) => world.SpawnNpc(_spawn);
}

/// <summary>Creates the ground-item entity described by a <see cref="GroundItemSpawn"/>.</summary>
internal sealed class SpawnGroundItemAction : ScenarioAction
{
    private readonly GroundItemSpawn _spawn;

    /// <summary>Initializes the action.</summary>
    internal SpawnGroundItemAction(Tick tick, GroundItemSpawn spawn)
        : base(tick)
    {
        _spawn = spawn;
    }

    /// <inheritdoc />
    public override string Describe() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"spawn-ground-item key={_spawn.Key.Value} map={_spawn.Map.Value} tile={_spawn.Tile.X},{_spawn.Tile.Y} item={_spawn.Item.Value} amount={_spawn.Amount} despawn={_spawn.DespawnTick}"
        );

    /// <inheritdoc />
    internal override void Apply(HarnessWorld world) => world.SpawnGroundItem(_spawn);
}

/// <summary>Enqueues one already-built command.</summary>
/// <typeparam name="T">The command struct type.</typeparam>
/// <remarks>
/// The canonical log records the command type only: the concrete payload is covered by the per-tick state
/// hashes, while the log stays a stable, culture-invariant description of the schedule.
/// </remarks>
internal sealed class RawCommandAction<T> : ScenarioAction
    where T : struct
{
    private readonly T _command;

    /// <summary>Initializes the action.</summary>
    internal RawCommandAction(Tick tick, in T command)
        : base(tick)
    {
        _command = command;
    }

    /// <inheritdoc />
    public override string Describe() => string.Create(CultureInfo.InvariantCulture, $"command {typeof(T).Name}");

    /// <inheritdoc />
    internal override void Apply(HarnessWorld world) => world.Enqueue(in _command);
}

/// <summary>Stages one already-built event fact for the next phase generation.</summary>
/// <typeparam name="T">The event struct type.</typeparam>
internal sealed class RawEventAction<T> : ScenarioAction
    where T : struct
{
    private readonly T _fact;

    /// <summary>Initializes the action.</summary>
    internal RawEventAction(Tick tick, in T fact)
        : base(tick)
    {
        _fact = fact;
    }

    /// <inheritdoc />
    public override string Describe() => string.Create(CultureInfo.InvariantCulture, $"event {typeof(T).Name}");

    /// <inheritdoc />
    internal override void Apply(HarnessWorld world) => world.InjectEvent(in _fact);
}

/// <summary>Writes a scripted vital value, for example to force a death transition.</summary>
internal sealed class SetVitalsAction : ScenarioAction
{
    private readonly EntityKey _key;
    private readonly int _hp;
    private readonly int? _mp;

    /// <summary>Initializes the action.</summary>
    internal SetVitalsAction(Tick tick, EntityKey key, int hp, int? mp)
        : base(tick)
    {
        _key = key;
        _hp = hp;
        _mp = mp;
    }

    /// <inheritdoc />
    public override string Describe() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"set-vitals key={_key.Value} hp={_hp} mp={(_mp is { } mp ? mp : -1)}"
        );

    /// <inheritdoc />
    internal override void Apply(HarnessWorld world)
    {
        var handle = world.FindHandle(_key);
        var vitals = world.World.Read<VitalPools>(handle);
        using var write = world.World.Write<VitalPools>(handle);
        write.Value = vitals with { Hp = _hp, Mp = _mp ?? vitals.Mp };
    }
}

/// <summary>Base type of the key-addressed command actions.</summary>
internal abstract class ScenarioCommandAction : ScenarioAction
{
    private readonly string _description;

    /// <summary>Initializes the action.</summary>
    protected ScenarioCommandAction(Tick tick, string description)
        : base(tick)
    {
        _description = description;
    }

    /// <inheritdoc />
    public sealed override string Describe() => _description;

    /// <inheritdoc />
    internal sealed override void Apply(HarnessWorld world) => Append(world);

    /// <summary>Resolves the scenario keys and enqueues the command.</summary>
    protected abstract void Append(HarnessWorld world);
}

/// <summary>Enqueues a <see cref="MoveCommand"/> for a scenario key.</summary>
internal sealed class MoveAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly uint _sequence;
    private readonly Direction _direction;
    private readonly MovementMode _mode;

    /// <summary>Initializes the action.</summary>
    internal MoveAction(Tick tick, uint sequence, EntityKey actor, Direction direction, MovementMode mode)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"move seq={sequence} actor={actor.Value} dir={direction} mode={mode}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _direction = direction;
        _mode = mode;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(new MoveCommand(world.FindHandle(_actor), _sequence, HeadingOf(_direction), _mode));

    private static byte HeadingOf(Direction direction)
    {
        var delta = direction.Delta();
        return Heading.FromVector(delta.X, delta.Y).Value;
    }
}

/// <summary>Enqueues an <see cref="Attack"/> for scenario keys.</summary>
internal sealed class AttackAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly EntityKey _target;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal AttackAction(Tick tick, uint sequence, EntityKey actor, EntityKey target)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"attack seq={sequence} actor={actor.Value} target={target.Value}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _target = target;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<Attack>(world.FindHandle(_actor), _sequence, new Attack(world.FindHandle(_target)))
        );
}

/// <summary>Enqueues a <see cref="DropItem"/> for a scenario key.</summary>
internal sealed class DropAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly uint _sequence;
    private readonly int _slot;
    private readonly int _amount;

    /// <summary>Initializes the action.</summary>
    internal DropAction(Tick tick, uint sequence, EntityKey actor, int slot, int amount)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"drop seq={sequence} actor={actor.Value} slot={slot} amount={amount}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _slot = slot;
        _amount = amount;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(new PlayerCommand<DropItem>(world.FindHandle(_actor), _sequence, new DropItem(_slot, _amount)));
}

/// <summary>Resolves the nearest ground stack of an item and enqueues a pickup for it.</summary>
/// <remarks>
/// A scenario cannot know the handle a drop or a loot roll will create, so the pickup names the item and the
/// action resolves the stack deterministically: the same tile first, then the lowest handle within the
/// one-tile pickup range.
/// </remarks>
internal sealed class PickupAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly ContentId<ItemDefinition> _item;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal PickupAction(Tick tick, uint sequence, EntityKey actor, ContentId<ItemDefinition> item)
        : base(
            tick,
            string.Create(CultureInfo.InvariantCulture, $"pickup seq={sequence} actor={actor.Value} item={item.Value}")
        )
    {
        _sequence = sequence;
        _actor = actor;
        _item = item;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world)
    {
        var actor = world.FindHandle(_actor);
        var actorPosition = world.World.Read<Position>(actor);
        var best = EntityHandle.None;
        var bestDistance = long.MaxValue;

        foreach (var handle in world.World.Query<GroundItem, Position>())
        {
            var ground = world.World.Read<GroundItem>(handle);
            if (!ground.Item.Equals(_item))
            {
                continue;
            }

            var position = world.World.Read<Position>(handle);
            if (!position.Map.Equals(actorPosition.Map))
            {
                continue;
            }

            var distance = Math.Max(
                Math.Abs((long)position.Tile.X - actorPosition.Tile.X),
                Math.Abs((long)position.Tile.Y - actorPosition.Tile.Y)
            );

            if (distance > 1)
            {
                continue;
            }

            if (distance < bestDistance || (distance == bestDistance && (best.IsNone || handle.CompareTo(best) < 0)))
            {
                best = handle;
                bestDistance = distance;
            }
        }

        if (best.IsNone)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scenario schedules a pickup of {_item} for {_actor} at tick {Tick.Value}, but no ground stack of that item is within one tile."
                )
            );
        }

        world.Enqueue(new PlayerCommand<PickUpItem>(actor, _sequence, new PickUpItem(best)));
    }
}

/// <summary>Enqueues a <see cref="UseItem"/> for a scenario key.</summary>
/// <remarks>
/// A consumable use is the fixture's only real experience producer: the inventory system emits the award in
/// the simulation phase and the leveling system consumes it in the post-simulation phase of the same tick, so
/// a scheduled use exercises the phase-staged event path instead of a synthetic fact.
/// </remarks>
internal sealed class UseItemAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly uint _sequence;
    private readonly int _inventorySlot;

    /// <summary>Initializes the action.</summary>
    internal UseItemAction(Tick tick, uint sequence, EntityKey actor, int inventorySlot)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"use-item seq={sequence} actor={actor.Value} slot={inventorySlot}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _inventorySlot = inventorySlot;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(new PlayerCommand<UseItem>(world.FindHandle(_actor), _sequence, new UseItem(_inventorySlot)));
}

/// <summary>Enqueues a <see cref="InviteToParty"/> for scenario keys.</summary>
internal sealed class PartyInviteAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly EntityKey _target;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal PartyInviteAction(Tick tick, uint sequence, EntityKey actor, EntityKey target)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"party-invite seq={sequence} actor={actor.Value} target={target.Value}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _target = target;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<InviteToParty>(
                world.FindHandle(_actor),
                _sequence,
                new InviteToParty(world.FindHandle(_target))
            )
        );
}

/// <summary>Enqueues a <see cref="AcceptParty"/> for scenario keys.</summary>
internal sealed class PartyAcceptAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly EntityKey _leader;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal PartyAcceptAction(Tick tick, uint sequence, EntityKey actor, EntityKey leader)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"party-accept seq={sequence} actor={actor.Value} leader={leader.Value}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _leader = leader;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<AcceptParty>(
                world.FindHandle(_actor),
                _sequence,
                new AcceptParty(world.FindHandle(_leader))
            )
        );
}

/// <summary>Enqueues a <see cref="LeaveParty"/> for a scenario key.</summary>
internal sealed class PartyLeaveAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal PartyLeaveAction(Tick tick, uint sequence, EntityKey actor)
        : base(tick, string.Create(CultureInfo.InvariantCulture, $"party-leave seq={sequence} actor={actor.Value}"))
    {
        _sequence = sequence;
        _actor = actor;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(new PlayerCommand<LeaveParty>(world.FindHandle(_actor), _sequence, new LeaveParty()));
}

/// <summary>Enqueues a <see cref="AllocateStat"/> for a scenario key.</summary>
internal sealed class AllocateStatAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly uint _sequence;
    private readonly AttributeKind _attribute;

    /// <summary>Initializes the action.</summary>
    internal AllocateStatAction(Tick tick, uint sequence, EntityKey actor, AttributeKind attribute)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"allocate-stat seq={sequence} actor={actor.Value} attribute={attribute}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _attribute = attribute;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<AllocateStat>(
                world.FindHandle(_actor),
                _sequence,
                new AllocateStat(_attribute, string.Empty)
            )
        );
}

/// <summary>Enqueues a <see cref="InviteToTrade"/> for scenario keys.</summary>
internal sealed class TradeInviteAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly EntityKey _target;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal TradeInviteAction(Tick tick, uint sequence, EntityKey actor, EntityKey target)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"trade-invite seq={sequence} actor={actor.Value} target={target.Value}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _target = target;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<InviteToTrade>(
                world.FindHandle(_actor),
                _sequence,
                new InviteToTrade(world.FindHandle(_target))
            )
        );
}

/// <summary>Enqueues a <see cref="AcceptTrade"/> for scenario keys.</summary>
internal sealed class TradeAcceptAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly EntityKey _target;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal TradeAcceptAction(Tick tick, uint sequence, EntityKey actor, EntityKey target)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"trade-accept seq={sequence} actor={actor.Value} target={target.Value}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _target = target;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<AcceptTrade>(
                world.FindHandle(_actor),
                _sequence,
                new AcceptTrade(world.FindHandle(_target))
            )
        );
}

/// <summary>Enqueues a <see cref="OfferTrade"/> for scenario keys.</summary>
internal sealed class TradeOfferAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly EntityKey _target;
    private readonly uint _sequence;
    private readonly int _slot;
    private readonly int _amount;

    /// <summary>Initializes the action.</summary>
    internal TradeOfferAction(Tick tick, uint sequence, EntityKey actor, EntityKey target, int slot, int amount)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"trade-offer seq={sequence} actor={actor.Value} target={target.Value} slot={slot} amount={amount}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _target = target;
        _slot = slot;
        _amount = amount;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<OfferTrade>(
                world.FindHandle(_actor),
                _sequence,
                new OfferTrade(world.FindHandle(_target), _slot, _amount)
            )
        );
}

/// <summary>Enqueues a <see cref="ConfirmTrade"/> for scenario keys.</summary>
internal sealed class TradeConfirmAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly EntityKey _target;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal TradeConfirmAction(Tick tick, uint sequence, EntityKey actor, EntityKey target)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"trade-confirm seq={sequence} actor={actor.Value} target={target.Value}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _target = target;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<ConfirmTrade>(
                world.FindHandle(_actor),
                _sequence,
                new ConfirmTrade(world.FindHandle(_target), -1)
            )
        );
}

/// <summary>Enqueues a <see cref="CancelTrade"/> for scenario keys.</summary>
internal sealed class TradeCancelAction : ScenarioCommandAction
{
    private readonly EntityKey _actor;
    private readonly EntityKey _target;
    private readonly uint _sequence;

    /// <summary>Initializes the action.</summary>
    internal TradeCancelAction(Tick tick, uint sequence, EntityKey actor, EntityKey target)
        : base(
            tick,
            string.Create(
                CultureInfo.InvariantCulture,
                $"trade-cancel seq={sequence} actor={actor.Value} target={target.Value}"
            )
        )
    {
        _sequence = sequence;
        _actor = actor;
        _target = target;
    }

    /// <inheritdoc />
    protected override void Append(HarnessWorld world) =>
        world.Enqueue(
            new PlayerCommand<CancelTrade>(
                world.FindHandle(_actor),
                _sequence,
                new CancelTrade(world.FindHandle(_target))
            )
        );
}
