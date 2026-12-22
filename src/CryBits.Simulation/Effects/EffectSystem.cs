using System.Text;
using CryBits.Content.Definitions;
using CryBits.Contracts.Events;
using CryBits.Core.Collections;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Equipment;
using CryBits.Simulation.Systems.Inventory;
using InventoryState = CryBits.Contracts.Components.InventoryState;
using Position = CryBits.Contracts.Components.Position;
using Progression = CryBits.Contracts.Components.Progression;
using Vitals = CryBits.Contracts.Components.Vitals;
using EquipmentSystemType = CryBits.Simulation.Systems.Equipment.EquipmentSystem;
using InventorySystemType = CryBits.Simulation.Systems.Inventory.InventorySystem;

namespace CryBits.Simulation.Effects;

/// <summary>
/// The one deterministic system that applies content effects to entities.
/// </summary>
/// <remarks>
/// <para>
/// Producers append <see cref="EffectRequest"/> values to the tick's command buffer; the item use
/// path does so after consuming a consumable, and future spells and dialogue rewards use the same
/// seam. The system drains the requests in insertion order, resolves the registered handler for
/// each effect record, and lets a handler append follow-up requests through
/// <see cref="EffectContext.Enqueue(CryBits.Core.Ids.EntityHandle, CryBits.Content.Definitions.Effect)"/>. Because every handler runs sequentially against the live
/// world in that fixed order, two effects never race and a replay applies the same sequence.
/// </para>
/// <para>
/// A request is ignored when its target is missing or dead, when a named source is missing or dead,
/// when the effect has no registered handler, or when the chain-depth or per-tick application limit
/// is reached. Those limits are what stop a self-enqueuing effect chain from looping forever; the
/// same effect applied at the same depth is deterministic on every host.
/// </para>
/// <para>
/// The system runs after the inventory system that produces its item-use requests and before the
/// equipment, shop, and dialogue systems so every writer of <see cref="CryBits.Contracts.Components.InventoryState"/>
/// and <see cref="CryBits.Contracts.Components.Vitals"/> has an explicit ordering path. It reads and
/// writes only through scoped ECS writes and never mutates static state.
/// </para>
/// <para>
/// <b>Ordering for producers.</b> Any system that adds <see cref="EffectRequest"/> values in
/// <see cref="SystemPhase.Simulation"/> must be explicitly ordered before this system, either with
/// <c>Before = [typeof(EffectSystem)]</c> or by the graph's declared ordering path. Effects added by a
/// later system wait the tick and apply with the next tick's requests. Module handlers that write module
/// components declare those writes in <see cref="EffectHandlerRegistry.Register{TEffect}"/>, and
/// <see cref="CreateDescriptor"/> merges them into the system's declared writes before the graph
/// validates.
/// </para>
/// <para>
/// Built-in handlers only write <see cref="CryBits.Contracts.Components.Position"/>,
/// <see cref="CryBits.Contracts.Components.Vitals"/>, and <see cref="CryBits.Contracts.Components.InventoryState"/>;
/// module components come from the handler registry declarations.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(Vitals),
        typeof(InventoryState),
        typeof(Progression),
    ],
    Writes = [
        typeof(Position),
        typeof(Vitals),
        typeof(InventoryState),
    ],
    After = [typeof(InventorySystemType)],
    Before = [typeof(EquipmentSystemType)],
    Cadence = 1)]
public sealed class EffectSystem : ISystem
{
    /// <summary>The default maximum zero-based chain depth one root request may reach.</summary>
    public const int DefaultMaxChainDepth = EffectLimits.MaxChainDepth;

    /// <summary>The default maximum number of effect requests applied in one tick.</summary>
    public const int DefaultMaxApplicationsPerTick = EffectLimits.MaxApplicationsPerTick;

    private readonly IInventoryReservationQuery? _reservations;
    private readonly EffectHandlerRegistry _handlers;
    private readonly EffectDispatch _dispatch;

    /// <summary>Initializes the effect system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam used when an effect adds or removes items, or <see langword="null"/>
    /// when no trade domain reserves slots. The composition root must pass the same instance used by
    /// the inventory, equipment, and shop systems.
    /// </param>
    /// <param name="handlers">
    /// The effect handler registry, or <see langword="null"/> for <see cref="EffectHandlerRegistry.BuiltIn"/>.
    /// </param>
    /// <param name="maxChainDepth">
    /// The maximum zero-based depth a follow-up chain may reach; must not be negative.
    /// </param>
    /// <param name="maxApplicationsPerTick">
    /// The maximum requests applied in one tick, including roots and follow-ups; must be positive.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="maxChainDepth"/> is negative or <paramref name="maxApplicationsPerTick"/> is not positive.
    /// </exception>
    public EffectSystem(
        IInventoryReservationQuery? reservations = null,
        EffectHandlerRegistry? handlers = null,
        int maxChainDepth = DefaultMaxChainDepth,
        int maxApplicationsPerTick = DefaultMaxApplicationsPerTick)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxChainDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxApplicationsPerTick);

        _reservations = reservations;
        _handlers = handlers ?? EffectHandlerRegistry.BuiltIn;
        _dispatch = new EffectDispatch(maxChainDepth, maxApplicationsPerTick);
    }

    /// <summary>The maximum zero-based chain depth this system allows.</summary>
    public int MaxChainDepth => _dispatch.MaxChainDepth;

    /// <summary>The maximum number of applications this system performs in one tick.</summary>
    public int MaxApplicationsPerTick => _dispatch.MaxApplications;

    /// <summary>The component types the registered handlers declare they read.</summary>
    public IReadOnlyList<Type> HandlerReads => _handlers.Reads;

    /// <summary>The component types the registered handlers declare they write.</summary>
    public IReadOnlyList<Type> HandlerWrites => _handlers.Writes;

    /// <summary>Builds the scheduler descriptor with every handler's declared component access.</summary>
    /// <param name="enforceWrites">
    /// Whether the scheduler refuses a write to a component outside the declared access.
    /// </param>
    /// <returns>The descriptor carrying the fixed engine access plus the handler declarations.</returns>
    public SystemDescriptor CreateDescriptor(bool enforceWrites = false) =>
        SystemDescriptor.FromInstance(this, null, null, enforceWrites)
            .WithAdditionalAccess(_handlers.Reads, _handlers.Writes);

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        _dispatch.Reset();

        if (context.Commands is { } commands)
        {
            var roots = commands.Get<EffectRequest>();
            for (var index = 0; index < roots.Length; index++)
            {
                _ = _dispatch.TryEnqueue(roots[index]);
            }
        }

        for (var index = 0; index < _dispatch.Count; index++)
        {
            ApplyRequest(context, _dispatch[index]);
        }
    }

    private void ApplyRequest(in SystemContext context, in EffectRequest request)
    {
        var world = context.World;

        if (request.Effect is null
            || request.Target.IsNone
            || !world.Entities.IsAlive(request.Target)
            || (world.Has<Vitals>(request.Target) && world.Read<Vitals>(request.Target).IsDead))
        {
            return;
        }

        if (!request.Source.IsNone
            && (!world.Entities.IsAlive(request.Source)
                || (world.Has<Vitals>(request.Source) && world.Read<Vitals>(request.Source).IsDead)))
        {
            return;
        }

        if (!_handlers.TryGet(request.Effect.GetType(), out var handler))
        {
            return;
        }

        // EffectAppliedEvent stores the discriminator inline in FixedString64. The registry refuses a
        // longer registered name; an unregistered handler with an oversized custom discriminator is
        // rejected instead of being silently truncated.
        if (Encoding.UTF8.GetByteCount(request.Effect.Type) > FixedString64.Capacity)
        {
            return;
        }

        var effectContext = new EffectContext(
            world,
            context.Content,
            context.Tick,
            context.Spatial,
            context.Events,
            _reservations,
            _dispatch,
            request.Source,
            request.Target,
            request.Depth);

        if (!handler.Apply(effectContext, request.Effect))
        {
            return;
        }

        context.Events?.Emit(
            new EffectAppliedEvent(
                request.Source,
                request.Target,
                FixedString64.From(request.Effect.Type),
                AmountOf(request.Effect),
                request.Depth,
                context.Tick.Tick));
    }

    private static long AmountOf(Effect effect) => effect switch
    {
        DamageEffect damage => damage.Amount,
        HealEffect heal => heal.Amount,
        ChangeVitalEffect change => change.Amount,
        GiveItemEffect give => give.Amount,
        TakeItemEffect take => take.Amount,
        GiveExperienceEffect experience => experience.Amount,
        ApplyStatusEffect apply => apply.DurationTicks,
        _ => 0,
    };
}
