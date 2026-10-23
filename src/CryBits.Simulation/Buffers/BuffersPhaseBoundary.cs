using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Buffers;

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
/// commands that were released before the phase, such as ingress spawns.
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
/// The boundary mutates the world only through structural command application and allocates nothing per
/// tick once the buffers are warm. It is success-path only: when a system throws, the host must call
/// <see cref="Reset"/> on the abort path so unapplied structural commands and an unswapped event
/// generation cannot leak into a later tick.
/// </para>
/// </remarks>
public sealed class BuffersPhaseBoundary : ISystemPhaseBoundary
{
    private readonly World _world;

    /// <summary>Initializes the boundary of one world.</summary>
    /// <param name="world">
    /// The world structural commands are applied to. The world is captured here because
    /// <see cref="ISystemPhaseBoundary.OnPhaseEntering"/> receives no tick context.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    public BuffersPhaseBoundary(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        _world = world;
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

    /// <summary>Opens the phase event generation and applies the structural commands released for the phase.</summary>
    /// <param name="phase">The phase whose systems are about to run.</param>
    public void OnPhaseEntering(SystemPhase phase)
    {
        Events.BeginPhase();
        Structural.Apply(_world);
    }

    /// <summary>Applies the structural commands of the phase and closes its event generation.</summary>
    /// <param name="phase">The phase whose systems just ran.</param>
    /// <param name="context">The tick context shared by every system of the tick.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="context"/> belongs to a different world than the one this boundary was built for.
    /// </exception>
    public void OnPhaseCompleted(SystemPhase phase, in SystemContext context)
    {
        if (!ReferenceEquals(context.World, _world))
        {
            throw new InvalidOperationException(
                "The phase boundary and the tick context must own the same world; structural commands are applied to the boundary's world.");
        }

        Structural.Apply(_world);
        Events.EndPhase();
    }

    /// <summary>Discards the unapplied structural commands and both event generations after an aborted phase.</summary>
    /// <remarks>
    /// Call this on the <c>ZoneState.AbortTick</c> path, after the exception left <c>Execute</c> and before
    /// the next tick begins. The command buffer is not touched: it is host-owned and drained by the ingress
    /// phase of the next tick.
    /// </remarks>
    public void Reset()
    {
        Structural.Clear();
        Events.Reset();
    }
}
