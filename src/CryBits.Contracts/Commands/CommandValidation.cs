using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Events;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// Connects a command validation failure to the rejection fact that ingress emits.
/// </summary>
/// <remarks>
/// <para>
/// The default ingress contract for a decoded command is: catch
/// <see cref="CommandValidationException"/>, call <see cref="ToRejection"/>, enqueue the resulting
/// <see cref="CommandRejectedEvent"/>, and continue. The session stays open and the tick does not abort,
/// because a rejected command changed nothing.
/// </para>
/// <para>
/// This is the only conversion the boundary needs; it exists so every ingress path reports the same
/// reason, actor, sequence, and tick instead of rebuilding the event by hand.
/// </para>
/// </remarks>
public static class CommandValidation
{
    /// <summary>Builds the rejection fact for a command that failed validation.</summary>
    /// <param name="exception">The validation failure raised by a command constructor.</param>
    /// <param name="actor">
    /// The acting handle the decoded message claimed, or <see cref="EntityHandle.None"/> when the message
    /// never carried a usable one.
    /// </param>
    /// <param name="sequence">
    /// The client sequence the decoded message claimed, or zero when the message never carried a usable
    /// one. A rejection is the one place where the sequence is allowed to be zero.
    /// </param>
    /// <param name="tick">The tick at which ingress processed the message.</param>
    /// <returns>The rejection fact to enqueue.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static CommandRejectedEvent ToRejection(
        CommandValidationException exception,
        EntityHandle actor,
        uint sequence,
        Tick tick)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return new CommandRejectedEvent(actor, sequence, exception.Reason, tick);
    }
}
