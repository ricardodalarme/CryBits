using CryBits.Gameplay.Server.Party;
using CryBits.Content.Catalogs;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Requests;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>
/// The bounded per-tick list of effect requests the effect system drains in insertion order.
/// </summary>
/// <remarks>
/// The dispatch owns both limits that stop an effect chain from looping: a maximum chain depth and a
/// maximum number of applications per tick. A handler can request follow-up effects only through the
/// dispatch, so both bounds apply to every built-in and module effect uniformly.
/// </remarks>
internal sealed class EffectDispatch
{
    private readonly List<EffectRequest> _pending = new();
    private readonly int _maxChainDepth;
    private readonly int _maxApplications;

    internal EffectDispatch(int maxChainDepth, int maxApplications)
    {
        _maxChainDepth = maxChainDepth;
        _maxApplications = maxApplications;
    }

    internal int Count => _pending.Count;

    internal EffectRequest this[int index] => _pending[index];

    internal int MaxChainDepth => _maxChainDepth;

    internal int MaxApplications => _maxApplications;

    internal void Reset() => _pending.Clear();

    internal bool TryEnqueue(in EffectRequest request)
    {
        if (request.Effect is null
            || request.Depth < 0
            || request.Depth > _maxChainDepth
            || _pending.Count >= _maxApplications)
        {
            return false;
        }

        _pending.Add(request);
        return true;
    }
}

/// <summary>
/// The per-request view an effect handler reads and uses to enqueue follow-up effects.
/// </summary>
/// <remarks>
/// The context is a <see langword="ref struct"/> so a handler cannot capture it in a field or a
/// closure. It exposes the pinned tick, world, content, target, source, and chain depth; the
/// <see cref="Enqueue(CryBits.Core.Ids.EntityHandle, CryBits.Content.Definitions.Effect)"/> helpers preserve the
/// source and increment the depth while respecting the tick's chain and application limits.
/// </remarks>
public readonly ref struct EffectContext
{
    private readonly EffectDispatch _dispatch;

    internal EffectContext(
        World world,
        ContentSnapshot content,
        TickContext tick,
        ZoneSpatialIndex spatial,
        EventBuffer? events,
        CommandBuffer? commands,
        IInventoryReservationQuery? reservations,
        EffectDispatch dispatch,
        CryBits.Core.Ids.EntityHandle source,
        CryBits.Core.Ids.EntityHandle target,
        int depth,
        IPartyQuery? parties,
        VariableStore? variables = null,
        ulong randomSeed = 0,
        IGameDay? day = null)
    {
        Day = day;
        Parties = parties;
        Variables = variables;
        RandomSeed = randomSeed;
        World = world;
        Content = content;
        Tick = tick;
        Spatial = spatial;
        Events = events;
        Commands = commands;
        Reservations = reservations;
        _dispatch = dispatch;
        Source = source;
        Target = target;
        Depth = depth;
    }

    /// <summary>The parties, or <see langword="null"/> when the host has none.</summary>
    public IPartyQuery? Parties { get; }

    /// <summary>The game day, or <see langword="null"/> when the host has none.</summary>
    public IGameDay? Day { get; }

    /// <summary>The world the effect changes.</summary>
    public World World { get; }

    /// <summary>The content snapshot pinned for the tick.</summary>
    public ContentSnapshot Content { get; }

    /// <summary>The timing context of the tick.</summary>
    public TickContext Tick { get; }

    /// <summary>The zone spatial index the caller must keep in step after a position write.</summary>
    public ZoneSpatialIndex Spatial { get; }

    /// <summary>The event buffer of the tick, or <see langword="null"/> when the graph has no boundary.</summary>
    public EventBuffer? Events { get; }

    /// <summary>The command buffer of the tick, or <see langword="null"/> when the graph has no boundary.</summary>
    public CommandBuffer? Commands { get; }

    /// <summary>The trade reservation seam used when an effect moves inventory items.</summary>
    public IInventoryReservationQuery? Reservations { get; }

    /// <summary>The entity the outcome is credited to, or <see cref="CryBits.Core.Ids.EntityHandle.None"/>.</summary>
    public CryBits.Core.Ids.EntityHandle Source { get; }

    /// <summary>The entity the effect targets.</summary>
    public CryBits.Core.Ids.EntityHandle Target { get; }

    /// <summary>The zero-based chain depth of this request.</summary>
    public int Depth { get; }

    /// <summary>The variable store, or <see langword="null"/> when the zone has none.</summary>
    public VariableStore? Variables { get; }

    /// <summary>A seed from the zone's effect stream, different for every application.</summary>
    public ulong RandomSeed { get; }

    /// <summary>Requests a follow-up effect on the same target, keeping the current source.</summary>
    /// <param name="target">The entity to receive the follow-up effect.</param>
    /// <param name="effect">The content effect to apply next.</param>
    /// <returns>
    /// <see langword="true"/> when the follow-up was accepted; <see langword="false"/> when it was
    /// rejected because the chain-depth or per-tick application limit was reached.
    /// </returns>
    public bool Enqueue(CryBits.Core.Ids.EntityHandle target, CryBits.Content.Definitions.Effect effect) =>
        Enqueue(Source, target, effect);

    /// <summary>Requests a follow-up effect with an explicit source and target.</summary>
    /// <param name="source">The entity the follow-up outcome is credited to.</param>
    /// <param name="target">The entity to receive the follow-up effect.</param>
    /// <param name="effect">The content effect to apply next.</param>
    /// <returns>
    /// <see langword="true"/> when the follow-up was accepted; <see langword="false"/> when it was
    /// rejected because the chain-depth or per-tick application limit was reached.
    /// </returns>
    public bool Enqueue(
        CryBits.Core.Ids.EntityHandle source,
        CryBits.Core.Ids.EntityHandle target,
        CryBits.Content.Definitions.Effect effect) =>
        _dispatch.TryEnqueue(new EffectRequest(source, target, effect, Depth + 1));
}
