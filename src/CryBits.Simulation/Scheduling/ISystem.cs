namespace CryBits.Simulation.Scheduling;

/// <summary>
/// A deterministic simulation system that the scheduler runs inside one phase.
/// </summary>
/// <remarks>
/// <para>
/// A system mutates the world only through the scoped write API and only for the components it declared
/// in <see cref="SystemAttribute.Writes"/>. It reads time and content identity from the context instead
/// of process state, and it draws randomness only from the zone random streams in the context.
/// </para>
/// <para>
/// Implementations must be stateless between ticks unless the state lives in components. The context is a
/// <see langword="ref struct"/>, so a system cannot store it.
/// </para>
/// </remarks>
public interface ISystem
{
    /// <summary>Runs the system for one tick.</summary>
    /// <param name="context">The immutable-by-reference tick context supplied by the scheduler.</param>
    void Execute(in SystemContext context);
}
