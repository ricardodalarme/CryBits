using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Harness.Scenarios;

/// <summary>
/// Schedules actions at one tick of a <see cref="HarnessScenario"/>.
/// </summary>
/// <remarks>
/// <para>
/// The tick builder is a thin, immutable-returning façade over <see cref="HarnessScenarioBuilder"/>: every
/// method schedules one action at the tick the builder was created for and returns the same tick builder, so
/// calls chain. Use <see cref="At(long)"/> to move to another tick or <see cref="Build"/> to finish.
/// </para>
/// <para>
/// Key-addressed helpers resolve a durable <see cref="EntityKey"/> to its zone handle when the action runs,
/// so a scenario never has to guess the slot an entity will occupy. Raw <see cref="Command{T}"/> remains
/// available for a scenario that already holds concrete handles.
/// </para>
/// </remarks>
public sealed class ScenarioTick
{
    private readonly HarnessScenarioBuilder _builder;
    private readonly Tick _tick;

    /// <summary>Initializes a tick builder.</summary>
    /// <param name="builder">The owning scenario builder.</param>
    /// <param name="tick">The tick the actions are scheduled at.</param>
    internal ScenarioTick(HarnessScenarioBuilder builder, Tick tick)
    {
        _builder = builder;
        _tick = tick;
    }

    /// <summary>Gets the tick the actions are scheduled at.</summary>
    public Tick Tick => _tick;

    /// <summary>Gets the owning scenario builder.</summary>
    public HarnessScenarioBuilder Builder => _builder;

    /// <summary>Enqueues an already-built command at this tick.</summary>
    /// <typeparam name="T">The command struct type.</typeparam>
    /// <param name="command">The command value.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick Command<T>(in T command)
        where T : struct => Add(new RawCommandAction<T>(_tick, in command));

    /// <summary>Stages an already-built event fact for the next phase generation at this tick.</summary>
    /// <typeparam name="T">The event struct type.</typeparam>
    /// <param name="fact">The event value.</param>
    /// <returns>This tick builder.</returns>
    /// <remarks>
    /// A staged fact is readable by the ingress phase only: each later phase reads what the phase before it
    /// emitted, exactly as it does for a fact emitted by the preceding tick. A scenario that must feed a
    /// post-simulation consumer scripts the state transition instead, through a command or
    /// <see cref="SetVitals"/>. Event injection is a test affordance, not a substitute for a system emitting
    /// its own facts.
    /// </remarks>
    public ScenarioTick Event<T>(in T fact)
        where T : struct => Add(new RawEventAction<T>(_tick, in fact));

    /// <summary>Schedules a move request.</summary>
    /// <param name="actor">The durable identity of the moving player or NPC.</param>
    /// <param name="direction">The cardinal direction to step in.</param>
    /// <param name="mode">The walking or running pace.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick Move(EntityKey actor, Direction direction, MovementMode mode = MovementMode.Walk) =>
        Add(new MoveAction(_tick, _builder.NextSequence(), actor, direction, mode));

    /// <summary>Schedules an attack request.</summary>
    /// <param name="actor">The durable identity of the attacker.</param>
    /// <param name="target">The durable identity of the victim.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick Attack(EntityKey actor, EntityKey target) =>
        Add(new AttackAction(_tick, _builder.NextSequence(), actor, target));

    /// <summary>Schedules a drop request.</summary>
    /// <param name="actor">The durable identity of the dropping character.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to drop from.</param>
    /// <param name="amount">The number of items to drop.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick Drop(EntityKey actor, int inventorySlot, int amount) =>
        Add(new DropAction(_tick, _builder.NextSequence(), actor, inventorySlot, amount));

    /// <summary>Schedules a pickup of the nearest ground stack of an item.</summary>
    /// <param name="actor">The durable identity of the picking character.</param>
    /// <param name="item">The item the stack must hold.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick Pickup(EntityKey actor, ContentId<ItemDefinition> item) =>
        Add(new PickupAction(_tick, _builder.NextSequence(), actor, item));

    /// <summary>Schedules the use of a consumable or equippable item from an inventory slot.</summary>
    /// <param name="actor">The durable identity of the using character.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to use.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick UseItem(EntityKey actor, int inventorySlot) =>
        Add(new UseItemAction(_tick, _builder.NextSequence(), actor, inventorySlot));

    /// <summary>Queues a stat point allocation.</summary>
    /// <param name="actor">The key that spends the point.</param>
    /// <param name="attribute">The attribute that receives it.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick AllocateStat(EntityKey actor, AttributeKind attribute) =>
        Add(new AllocateStatAction(_tick, _builder.NextSequence(), actor, attribute));

    /// <summary>Queues a party invitation.</summary>
    /// <param name="actor">The inviting key.</param>
    /// <param name="target">The invited key.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick PartyInvite(EntityKey actor, EntityKey target) =>
        Add(new PartyInviteAction(_tick, _builder.NextSequence(), actor, target));

    /// <summary>Schedules a party accept.</summary>
    /// <param name="actor">The durable identity of the accepting player.</param>
    /// <param name="leader">The durable identity of the inviting leader.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick PartyAccept(EntityKey actor, EntityKey leader) =>
        Add(new PartyAcceptAction(_tick, _builder.NextSequence(), actor, leader));

    /// <summary>Schedules a party leave.</summary>
    /// <param name="actor">The durable identity of the leaving player.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick PartyLeave(EntityKey actor) =>
        Add(new PartyLeaveAction(_tick, _builder.NextSequence(), actor));

    /// <summary>Schedules a trade invite.</summary>
    /// <param name="actor">The durable identity of the inviting player.</param>
    /// <param name="target">The durable identity of the invited player.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick TradeInvite(EntityKey actor, EntityKey target) =>
        Add(new TradeInviteAction(_tick, _builder.NextSequence(), actor, target));

    /// <summary>Schedules a trade offer.</summary>
    /// <param name="actor">The durable identity of the offering player.</param>
    /// <param name="target">The durable identity of the other participant.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to offer.</param>
    /// <param name="amount">The number of items to offer.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick TradeOffer(EntityKey actor, EntityKey target, int inventorySlot, int amount) =>
        Add(new TradeOfferAction(_tick, _builder.NextSequence(), actor, target, inventorySlot, amount));

    /// <summary>Schedules a trade confirmation.</summary>
    /// <param name="actor">The durable identity of the confirming player.</param>
    /// <param name="target">The durable identity of the other participant.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick TradeConfirm(EntityKey actor, EntityKey target) =>
        Add(new TradeConfirmAction(_tick, _builder.NextSequence(), actor, target));

    /// <summary>Schedules a trade cancellation.</summary>
    /// <param name="actor">The durable identity of the cancelling player.</param>
    /// <param name="target">The durable identity of the other participant.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick TradeCancel(EntityKey actor, EntityKey target) =>
        Add(new TradeCancelAction(_tick, _builder.NextSequence(), actor, target));

    /// <summary>Schedules a scripted vital write.</summary>
    /// <param name="actor">The durable identity of the entity.</param>
    /// <param name="hp">The hit points to write.</param>
    /// <param name="mp">The magic points to write, or <see langword="null"/> to keep the current value.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick SetVitals(EntityKey actor, int hp, int? mp = null) =>
        Add(new SetVitalsAction(_tick, actor, hp, mp));

    /// <summary>Schedules a scripted death by writing zero hit points.</summary>
    /// <param name="actor">The durable identity of the entity.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick Kill(EntityKey actor) => SetVitals(actor, hp: 0);

    /// <summary>Spawns a player at this tick from a full spawn record.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick SpawnPlayer(PlayerSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        _builder.RegisterKey(spawn.Key);
        _builder.RegisterTile(spawn.Map, spawn.Tile);
        _builder.Add(new SpawnPlayerAction(_tick, spawn));
        return this;
    }

    /// <summary>Spawns a non-player character at this tick from a full spawn record.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick SpawnNpc(NpcSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        _builder.RegisterKey(spawn.Key);
        _builder.RegisterTile(spawn.Map, spawn.Tile);
        _builder.Add(new SpawnNpcAction(_tick, spawn));
        return this;
    }

    /// <summary>Places a ground stack at this tick from a full spawn record.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>This tick builder.</returns>
    public ScenarioTick SpawnGroundItem(GroundItemSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        _builder.RegisterKey(spawn.Key);
        _builder.Add(new SpawnGroundItemAction(_tick, spawn));
        return this;
    }

    /// <summary>Moves scheduling to another tick.</summary>
    /// <param name="tick">The tick number.</param>
    /// <returns>A tick builder for the new tick.</returns>
    public ScenarioTick At(long tick) => _builder.At(tick);

    /// <summary>Moves scheduling to another tick.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>A tick builder for the new tick.</returns>
    public ScenarioTick At(Tick tick) => _builder.At(tick);

    /// <summary>Builds the immutable scenario.</summary>
    /// <returns>The scenario.</returns>
    public HarnessScenario Build() => _builder.Build();

    /// <summary>Schedules one action at this tick.</summary>
    private ScenarioTick Add(ScenarioAction action)
    {
        _builder.Add(action);
        return this;
    }
}
