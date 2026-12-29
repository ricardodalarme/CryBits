using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Contracts.Commands;

/// <summary>
/// Argument validation shared by the command contracts, built-in and of games. Call it from <see cref="Modules.ICheckedCommand.Check"/>.
/// </summary>
/// <remarks>
/// <para>
/// The guards reject values that no client command may carry and raise
/// <see cref="CommandValidationException"/> with the matching <see cref="CommandRejectionReason"/>, so
/// ingress can report the failure without decoding a message. They are ingress-boundary checks, not the
/// gameplay validation that produces
/// <see cref="CommandRejectedEvent"/>: a value that is in range
/// here can still be rejected by the simulation for a state or permission reason.
/// </para>
/// <para>
/// A guard never tears down a session and never aborts a tick. The caller catches the exception, emits a
/// rejection via <see cref="CommandValidation.ToRejection"/>, and continues.
/// </para>
/// </remarks>
public static class CommandGuard
{
    /// <summary>Rejects the reserved zero client sequence.</summary>
    /// <param name="sequence">The client command sequence.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, with
    /// <see cref="CommandRejectionReason.InvalidSequence"/>.
    /// </exception>
    public static void Sequence(uint sequence)
    {
        if (sequence == 0)
        {
            throw new CommandValidationException(
                CommandRejectionReason.InvalidSequence,
                "The command sequence must be non-zero; zero is reserved for system commands."
            );
        }
    }

    /// <summary>Rejects an absent entity handle.</summary>
    /// <param name="handle">The handle to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the handle.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="handle"/> is <see cref="EntityHandle.None"/>, with
    /// <see cref="CommandRejectionReason.OutOfRange"/>.
    /// </exception>
    public static void Required(EntityHandle handle, string parameterName)
    {
        if (handle.IsNone)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{parameterName} must name a real entity; EntityHandle.None is not a command target."
            );
        }
    }

    /// <summary>Rejects a slot index outside a fixed-size slot collection.</summary>
    /// <param name="slot">The zero-based slot index.</param>
    /// <param name="capacity">The number of slots in the collection.</param>
    /// <param name="parameterName">The name of the parameter that carries the index.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="slot"/> is negative or not smaller than <paramref name="capacity"/>, with
    /// <see cref="CommandRejectionReason.OutOfRange"/>.
    /// </exception>
    public static void Slot(int slot, int capacity, string parameterName)
    {
        if ((uint)slot >= (uint)capacity)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{parameterName} must be non-negative and smaller than {capacity}."
            );
        }
    }

    /// <summary>Rejects a non-positive item amount.</summary>
    /// <param name="amount">The amount to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the amount.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="amount"/> is zero or negative, with
    /// <see cref="CommandRejectionReason.OutOfRange"/>.
    /// </exception>
    public static void Amount(int amount, string parameterName)
    {
        if (amount <= 0)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{parameterName} must be positive; a command cannot move zero items."
            );
        }
    }

    /// <summary>Rejects a value that is not a defined member of an enum.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="value">The value to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the value.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="value"/> is not a defined member, with
    /// <see cref="CommandRejectionReason.OutOfRange"/>.
    /// </exception>
    public static void Defined<TEnum>(TEnum value, string parameterName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{parameterName} carries {value}, which {typeof(TEnum).Name} does not define."
            );
        }
    }

    /// <summary>Rejects a direction that is not one of the four cardinals.</summary>
    /// <param name="direction">The direction to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the direction.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="direction"/> is not a cardinal direction, with
    /// <see cref="CommandRejectionReason.OutOfRange"/>.
    /// </exception>
    public static void CardinalDirection(Direction direction, string parameterName)
    {
        if (!direction.IsCardinal())
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{parameterName} must be one of the four cardinal directions."
            );
        }
    }

    /// <summary>Rejects an empty map identity.</summary>
    /// <param name="map">The map identity to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the identity.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="map"/> is empty, with <see cref="CommandRejectionReason.OutOfRange"/>.
    /// </exception>
    public static void NonEmpty(MapId map, string parameterName)
    {
        if (map.IsEmpty)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{parameterName} must not be an empty map identity."
            );
        }
    }

    /// <summary>Rejects an empty content identity.</summary>
    /// <typeparam name="T">The content definition kind the identity belongs to.</typeparam>
    /// <param name="content">The content identity to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the identity.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="content"/> is empty, with <see cref="CommandRejectionReason.OutOfRange"/>.
    /// </exception>
    public static void NonEmpty<T>(ContentId<T> content, string parameterName)
    {
        if (content.IsEmpty)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{parameterName} must not be an empty {typeof(T).Name} identity."
            );
        }
    }

    /// <summary>Rejects chat text that carries no visible character.</summary>
    /// <param name="text">The bounded chat text to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the text.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="text"/> is empty or only ASCII whitespace, with
    /// <see cref="CommandRejectionReason.InvalidMessage"/>.
    /// </exception>
    /// <remarks>
    /// The check runs over the stored UTF-8 bytes, so it allocates nothing. Any non-ASCII byte counts as
    /// content: a message made only of non-ASCII whitespace is still rejected by the chat filter, not
    /// here.
    /// </remarks>
    public static void NonBlank(FixedString256 text, string parameterName)
    {
        if (IsBlank(text.AsSpan()))
        {
            throw new CommandValidationException(
                CommandRejectionReason.InvalidMessage,
                $"{parameterName} must contain at least one non-whitespace character."
            );
        }
    }

    private static bool IsBlank(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
        {
            return true;
        }

        foreach (var value in utf8)
        {
            if (!IsAsciiWhitespace(value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAsciiWhitespace(byte value) =>
        value is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r' or 0x0B or 0x0C;
}
