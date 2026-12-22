namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// The structured rejection a command contract raises when a value cannot be a client command at all.
/// </summary>
/// <remarks>
/// <para>
/// This is an ingress-boundary signal, not a gameplay verdict. A command constructor raises it for values
/// that no client is ever allowed to send, such as a zero sequence, an absent actor, or an empty chat
/// message. A value that passes these guards can still be rejected by the simulation, which answers with
/// <see cref="CryBits.Simulation.Contracts.Events.CommandRejectedEvent"/> instead.
/// </para>
/// <para>
/// Ingress catches this exception, emits
/// <see cref="CryBits.Simulation.Contracts.Events.CommandRejectedEvent"/> carrying
/// <see cref="Reason"/>, and keeps the session alive: it never tears the session down and never aborts the
/// tick. <see cref="CommandValidation.ToRejection"/> builds that event. Anything else thrown while
/// decoding a message is a malformed-frame fault and is not this contract.
/// </para>
/// <para>
/// The constructor guards map every failure to one reason. A zero or non-monotonic client sequence is
/// <see cref="CommandRejectionReason.InvalidSequence"/>; an absent handle, an out-of-range slot or
/// amount, an undefined enum member, a non-cardinal direction, and an empty identity are
/// <see cref="CommandRejectionReason.OutOfRange"/>; an empty or whitespace-only message is
/// <see cref="CommandRejectionReason.InvalidMessage"/>. The remaining reasons are gameplay verdicts and
/// are never raised here: the simulation reports them through the rejection event after the value passed
/// this boundary.
/// </para>
/// </remarks>
public sealed class CommandValidationException : Exception
{
    /// <summary>Creates a validation failure with a structured reason.</summary>
    /// <param name="reason">The stable reason the command cannot be accepted.</param>
    /// <param name="message">A human-readable description; never parsed by a client.</param>
    public CommandValidationException(CommandRejectionReason reason, string message)
        : base(message) => Reason = reason;

    /// <summary>Creates a validation failure that wraps an underlying decoding failure.</summary>
    /// <param name="reason">The stable reason the command cannot be accepted.</param>
    /// <param name="message">A human-readable description; never parsed by a client.</param>
    /// <param name="innerException">The failure that caused the validation to fail.</param>
    public CommandValidationException(CommandRejectionReason reason, string message, Exception innerException)
        : base(message, innerException) => Reason = reason;

    /// <summary>Gets the stable reason the command was rejected.</summary>
    /// <remarks>
    /// The value travels to the client in a rejection event, so it is wire data: never reinterpret an
    /// existing reason for a different cause.
    /// </remarks>
    public CommandRejectionReason Reason { get; }
}
