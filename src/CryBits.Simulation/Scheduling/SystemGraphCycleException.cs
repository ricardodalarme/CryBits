namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The graph build failure raised when the ordering constraints of one phase form a cycle.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Cycle"/> lists the systems on the cycle in execution order, starting at the system the
/// validation reached last: a cycle <c>A → B → A</c> is reported as <c>[A, B]</c> and the message spells
/// out the closing edge. The first element is repeated at the end of the message, not in the list.
/// </para>
/// <para>
/// The failure is deterministic: the walk starts at the first declared system of the phase and follows
/// constraints in declaration order, so the same declarations always report the same cycle.
/// </para>
/// </remarks>
public sealed class SystemGraphCycleException : SystemGraphException
{
    /// <summary>Creates a cycle failure.</summary>
    /// <param name="message">A human-readable description naming the closing edge.</param>
    /// <param name="cycle">The systems on the cycle, in execution order.</param>
    internal SystemGraphCycleException(string message, IReadOnlyList<Type> cycle)
        : base(SystemGraphErrorCode.Cycle, message, cycle)
    {
        Cycle = Participants;
    }

    /// <summary>The systems on the cycle, in execution order.</summary>
    public IReadOnlyCollection<Type> Cycle { get; }
}
