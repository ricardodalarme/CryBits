using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

using CryBits.Simulation.Buffers;

namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The scheduler phase boundary that owns the command, event, and structural buffers of one zone.
/// </summary>
/// <remarks>
/// <para>
/// The adapter is the only place buffers are opened, closed, and applied. Systems never call a boundary
/// method themselves: they append commands and structural commands and emit events through
/// <see cref="SystemContext"/>, and the graph invokes this boundary between phases in the fixed phase
/// order.
/// </para>
/// <para>
/// The phase protocol is:
/// </para>
/// <list type="number">
/// <item><description>
/// <see cref="OnPhaseEntering"/> opens the event generation of the phase and applies the structural
/// commands that were released before the phase, such as ingress spawns. On the ingress entry it also
/// starts the tick for the buffers, dropping the previous tick's rejection facts.
/// </description></item>
/// <item><description>
/// The systems of the phase run and append to the buffers.
/// </description></item>
/// <item><description>
/// <see cref="OnPhaseCompleted"/> applies the structural commands the phase emitted, then closes the event
/// generation, so the events become readable by the next phase.
/// </description></item>
/// </list>
/// <para>
/// Structural rejection facts accumulate for the whole tick, across every phase batch, and are read after
/// the tick from <see cref="StructuralCommandBuffer.Rejections"/>. A host that drives phases itself calls
/// <see cref="BeginTick"/> once per tick; a host that only calls <c>Execute</c> gets the same reset from
/// the ingress phase entry.
/// </para>
/// <para>
/// Applying a structural spawn or <c>AddComponent&lt;Position&gt;</c> does not index the entity. The host
/// (or the W4-G spawn/despawn systems) must reconcile <see cref="Ecs.Spatial.ZoneSpatialIndex"/> after the
/// boundary applies the batch, and unindex a destroyed entity, or
/// <see cref="Ecs.Spatial.ZoneSpatialIndex.Validate"/> fails.
/// </para>
/// <para>
/// The boundary mutates the world only through structural command application and allocates nothing per
/// tick once the buffers are warm. It is success-path only: when a system throws, the host must call
/// <see cref="Reset"/> on the abort path so unapplied structural commands, an unswapped event generation,
/// and unconsumed commands cannot leak into a later tick.
/// </para>
/// <para>
/// <b>Whole-tick capture.</b> <see cref="EventBuffer"/> keeps two generations, so only the last completed
/// phase's facts survive until the boundary is read. A host that needs every fact of the tick attaches an
/// <see cref="IPhaseEventSink"/> (typically a <see cref="TickEventAccumulator"/>): the boundary hands it each
/// generation right after <see cref="EventBuffer.EndPhase"/> and resets it when a tick begins and on the
/// abort path. Without a sink the boundary behaves exactly as before.
/// </para>
/// </remarks>
public sealed class BuffersPhaseBoundary : ISystemPhaseBoundary
{
    private readonly World _world;
    private readonly IPhaseEventSink? _phaseEvents;

    /// <summary>Initializes the boundary of one world.</summary>
    /// <param name="world">
    /// The world structural commands are applied to. The world is captured here because
    /// <see cref="ISystemPhaseBoundary.OnPhaseEntering"/> receives no tick context.
    /// </param>
    /// <param name="phaseEvents">
    /// The whole-tick event sink that captures each closed event generation, or <see langword="null"/> when
    /// the host reads only the last phase's facts.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    public BuffersPhaseBoundary(World world, IPhaseEventSink? phaseEvents = null)
    {
        ArgumentNullException.ThrowIfNull(world);

        _world = world;
        _phaseEvents = phaseEvents;
        Commands = new CommandBuffer();
        Events = new EventBuffer();
        Structural = new StructuralCommandBuffer();
    }

    /// <summary>The commands systems consume and append during the tick.</summary>
    public CommandBuffer Commands { get; }

    /// <summary>The phase-staged event buffer.</summary>
    public EventBuffer Events { get; }

    /// <summary>The structural commands applied at phase boundaries.</summary>
    public StructuralCommandBuffer Structural { get; }

    /// <summary>The whole-tick event sink, or <see langword="null"/> when none is attached.</summary>
    public IPhaseEventSink? PhaseEvents => _phaseEvents;

    /// <summary>Starts a tick for the buffers.</summary>
    /// <remarks>
    /// <para>
    /// Drops the rejection facts of the previous tick so a host that reads
    /// <see cref="StructuralCommandBuffer.Rejections"/> after the tick observes exactly one tick's
    /// failures. Pending commands, the command buffer, and the event generations are untouched: ingress may
    /// already have queued commands, and the event buffer's cross-tick generation is legal.
    /// </para>
    /// <para>
    /// It also resets the whole-tick event sink, so the facts a host drained after the previous tick cannot
    /// leak into this one.
    /// </para>
    /// <para>
    /// <see cref="OnPhaseEntering"/> performs the same reset when the ingress phase begins, so calling this
    /// method is only required by a host that does not drive the fixed phase order through the graph.
    /// Calling it more than once per tick is harmless.
    /// </para>
    /// </remarks>
    public void BeginTick()
    {
        Structural.ClearRejections();
        _phaseEvents?.Reset();
    }

    /// <summary>Opens the phase event generation and applies the structural commands released for the phase.</summary>
    /// <param name="phase">The phase whose systems are about to run.</param>
    public void OnPhaseEntering(SystemPhase phase)
    {
        if (phase == SystemPhase.Ingress)
        {
            Structural.ClearRejections();
            _phaseEvents?.Reset();
        }

        Events.BeginPhase();
        Structural.Apply(_world);
    }

    /// <summary>Applies the structural commands of the phase and closes its event generation.</summary>
    /// <param name="phase">The phase whose systems just ran.</param>
    /// <param name="context">The tick context shared by every system of the tick.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="context"/> belongs to a different world, or it carries buffers that are not this
    /// boundary's.
    /// </exception>
    public void OnPhaseCompleted(SystemPhase phase, in SystemContext context)
    {
        if (!ReferenceEquals(context.World, _world))
        {
            throw new InvalidOperationException(
                "The phase boundary and the tick context must own the same world; structural commands are applied to the boundary's world.");
        }

        if (!ReferenceEquals(context.Commands, Commands)
            || !ReferenceEquals(context.Events, Events)
            || !ReferenceEquals(context.Structural, Structural))
        {
            throw new InvalidOperationException(
                "The phase boundary and the tick context must own the same buffers; a context built for another boundary would apply and stage into the wrong buffers.");
        }

        Structural.Apply(_world);
        Events.EndPhase();
        _phaseEvents?.Capture(Events);
    }

    /// <summary>
    /// Discards the unconsumed commands, the unapplied structural commands, both event generations, and the
    /// accumulated rejection facts after an aborted phase.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Call this on the <c>ZoneState.AbortTick</c> path, after the exception left <c>Execute</c> and before
    /// the next tick begins. The boundary owns <see cref="Commands"/>, so the commands of a tick that will
    /// not complete are dropped instead of being consumed by a later tick.
    /// </para>
    /// <para>
    /// The rejection facts of the aborted tick are dropped too: the tick did not complete, so its facts
    /// must not be read as if it had. The whole-tick event sink is reset for the same reason: an aborted tick
    /// is not authoritative, so its facts must never be fanned out.
    /// </para>
    /// </remarks>
    public void Reset()
    {
        Commands.Clear();
        Structural.Clear();
        Events.Reset();
        _phaseEvents?.Reset();
    }
}
