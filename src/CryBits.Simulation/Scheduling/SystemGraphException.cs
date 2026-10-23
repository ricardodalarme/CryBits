namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The structured failure a <see cref="SystemGraph"/> raises when a set of systems cannot form a
/// deterministic plan.
/// </summary>
/// <remarks>
/// <para>
/// A graph build failure is a deployment or startup error, never a per-tick runtime error: a validated
/// graph cannot fail again during execution. The exception therefore stops composition instead of
/// degrading the simulation.
/// </para>
/// <para>
/// <see cref="Participants"/> names the types involved in the failure, in a deterministic order, so a
/// startup log points at the declarations that must change. For a cycle the participants are the systems
/// on the cycle in execution order; see <see cref="SystemGraphCycleException.Cycle"/>.
/// </para>
/// </remarks>
public class SystemGraphException : InvalidOperationException
{
    /// <summary>Creates a graph build failure with no named participants.</summary>
    /// <param name="code">The stable failure category.</param>
    /// <param name="message">A human-readable description; never parsed by a client.</param>
    public SystemGraphException(SystemGraphErrorCode code, string message)
        : this(code, message, [])
    {
    }

    /// <summary>Creates a graph build failure that names the types involved.</summary>
    /// <param name="code">The stable failure category.</param>
    /// <param name="message">A human-readable description; never parsed by a client.</param>
    /// <param name="participants">The types involved in the failure, in a deterministic order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="participants"/> is <see langword="null"/>.</exception>
    public SystemGraphException(
        SystemGraphErrorCode code,
        string message,
        IReadOnlyList<Type> participants)
        : base(message)
    {
        ArgumentNullException.ThrowIfNull(participants);

        var copy = new Type[participants.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = participants[i];
        }

        Code = code;
        Participants = Array.AsReadOnly(copy);
    }

    /// <summary>The stable failure category.</summary>
    public SystemGraphErrorCode Code { get; }

    /// <summary>
    /// The types involved in the failure, in a deterministic order.
    /// </summary>
    /// <remarks>
    /// The collection is an ordered <see cref="IReadOnlyList{T}"/>, not a set: its positions are part of the
    /// diagnostic contract (for a cycle, they are the execution order of the systems on the cycle).
    /// </remarks>
    public IReadOnlyList<Type> Participants { get; }
}
