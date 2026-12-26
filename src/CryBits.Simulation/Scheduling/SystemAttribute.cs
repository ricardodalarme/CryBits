namespace CryBits.Simulation.Scheduling;

/// <summary>
/// Declares the scheduling contract of a system: its phase, component access, ordering, and cadence.
/// </summary>
/// <remarks>
/// <para>
/// The attribute is read once at startup, when the graph descriptor is built. It is never read during
/// tick execution, so a system cannot change its declared contract after the graph validated it.
/// </para>
/// <para>
/// <see cref="Reads"/> and <see cref="Writes"/> name component struct types that must already be
/// registered in the world's component registry. <see cref="After"/> and <see cref="Before"/> name system
/// types in the same phase; naming a system in another phase is a graph build failure.
/// </para>
/// <para>
/// <see cref="Cadence"/> is the raw every-N interval: one means every tick. It is the attribute-side
/// representation of <see cref="TickCadence"/> because attribute arguments cannot carry a struct.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [System(
///     Phase = SystemPhase.Simulation,
///     Reads = [typeof(Position)],
///     Writes = [typeof(VitalPools)],
///     After = [typeof(MovementSystem)],
///     Cadence = 1)]
/// public sealed class CombatSystem : ISystem
/// {
///     public void Execute(in SystemContext context) { }
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class SystemAttribute : Attribute
{
    /// <summary>The phase the system runs in.</summary>
    /// <remarks>Defaults to <see cref="SystemPhase.Simulation"/>, the core state-transition phase.</remarks>
    public SystemPhase Phase { get; init; } = SystemPhase.Simulation;

    /// <summary>The component types the system reads without writing.</summary>
    /// <remarks>
    /// A read type must be registered in the world's component registry. Reading a type the system also
    /// writes is allowed and recorded by the descriptor.
    /// </remarks>
    public Type[] Reads { get; init; } = [];

    /// <summary>The component types the system writes.</summary>
    /// <remarks>
    /// Two systems that write the same component in the same phase must have an explicit ordering path
    /// between them, otherwise the graph rejects the plan as ambiguous.
    /// </remarks>
    public Type[] Writes { get; init; } = [];

    /// <summary>The system types that must run before this system in the same phase.</summary>
    public Type[] After { get; init; } = [];

    /// <summary>The system types that must run after this system in the same phase.</summary>
    public Type[] Before { get; init; } = [];

    /// <summary>The name other systems order themselves against, such as <c>mygame.mining</c>.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// A group this system belongs to, such as <c>rpg.combat</c>. Ordering against a stage orders against
    /// every system in it, so a module does not have to know which systems are there.
    /// </summary>
    public string? Stage { get; init; }

    /// <summary>System or stage names that must run before this system in the same phase.</summary>
    public string[] RunsAfter { get; init; } = [];

    /// <summary>System or stage names that must run after this system in the same phase.</summary>
    public string[] RunsBefore { get; init; } = [];

    /// <summary>The every-N tick interval, where one means every tick.</summary>
    /// <remarks>Must be positive. Defaults to every tick.</remarks>
    public int Cadence { get; init; } = 1;
}
