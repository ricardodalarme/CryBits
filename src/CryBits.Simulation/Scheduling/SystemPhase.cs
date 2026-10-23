namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The fixed execution phase that a system declares.
/// </summary>
/// <remarks>
/// <para>
/// Phases always run in the numeric order declared here, regardless of registration order, system name,
/// or ordering constraints. An ordering constraint that points at a system in another phase is rejected
/// at graph build time, so a phase boundary can never be crossed by a constraint.
/// </para>
/// <para>
/// The values are stable: the numeric value is the execution order and must not be reassigned. Do not
/// persist them; they are scheduling metadata, not wire data.
/// </para>
/// </remarks>
public enum SystemPhase
{
    /// <summary>
    /// Turns validated session commands into simulation commands. Runs before any simulation work.
    /// </summary>
    Ingress = 0,

    /// <summary>
    /// Produces the commands and plans the simulation consumes, such as AI decisions and path planning.
    /// </summary>
    PreSimulation = 1,

    /// <summary>
    /// Core deterministic state transitions: movement, combat, vitals, inventory, and similar systems.
    /// </summary>
    Simulation = 2,

    /// <summary>
    /// Reacts to the facts of the current tick and resolves lifecycle, such as death and respawn.
    /// </summary>
    PostSimulation = 3,

    /// <summary>
    /// Cross-zone aggregates and atomic multi-entity operations, such as parties and trades.
    /// </summary>
    /// <remarks>
    /// In a per-zone graph this phase is zone-bound: it can only see the zone's own world, so it handles
    /// the zone-local part of a domain operation. The real cross-zone global domain is the
    /// <c>WorldCoordinator</c> introduced by W7-D, which runs between zone simulation and replication and
    /// is not part of any zone graph.
    /// </remarks>
    GlobalDomain = 4,

    /// <summary>
    /// Builds the change frames and per-observer snapshots of the finished tick.
    /// </summary>
    Replication = 5,

    /// <summary>
    /// Extracts immutable character snapshots and enqueues durable work. Never performs database I/O.
    /// </summary>
    Persistence = 6,
}
