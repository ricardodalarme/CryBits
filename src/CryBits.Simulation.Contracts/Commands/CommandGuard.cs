using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// Argument validation shared by the command contracts.
/// </summary>
/// <remarks>
/// The guards reject values that no client command may carry. They are programmer and ingress-boundary
/// checks, not the gameplay validation that produces
/// <see cref="CryBits.Simulation.Contracts.Events.CommandRejectedEvent"/>: a value that is in range
/// here can still be rejected by the simulation.
/// </remarks>
internal static class CommandGuard
{
    /// <summary>Rejects the reserved zero client sequence.</summary>
    /// <param name="sequence">The client command sequence.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sequence"/> is zero.</exception>
    public static void Sequence(uint sequence)
    {
        if (sequence == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sequence),
                sequence,
                "A client command sequence must be non-zero; zero is reserved for system commands.");
        }
    }

    /// <summary>Rejects an absent entity handle.</summary>
    /// <param name="handle">The handle to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the handle.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="handle"/> is <see cref="EntityHandle.None"/>.</exception>
    public static void Required(EntityHandle handle, string parameterName)
    {
        if (handle.IsNone)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                handle,
                "A command must name a real entity; use a concrete handle instead of EntityHandle.None.");
        }
    }

    /// <summary>Rejects a slot index outside a fixed-size slot collection.</summary>
    /// <param name="slot">The zero-based slot index.</param>
    /// <param name="capacity">The number of slots in the collection.</param>
    /// <param name="parameterName">The name of the parameter that carries the index.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="slot"/> is negative or not smaller than <paramref name="capacity"/>.
    /// </exception>
    public static void Slot(int slot, int capacity, string parameterName)
    {
        if ((uint)slot >= (uint)capacity)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                slot,
                $"A slot index must be non-negative and smaller than {capacity}.");
        }
    }

    /// <summary>Rejects a non-positive item amount.</summary>
    /// <param name="amount">The amount to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the amount.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is zero or negative.</exception>
    public static void Amount(int amount, string parameterName) =>
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount, parameterName);

    /// <summary>Rejects a value that is not a defined member of an enum.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="value">The value to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the value.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is not a defined member.</exception>
    public static void Defined<TEnum>(TEnum value, string parameterName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"{typeof(TEnum).Name} does not define the value {value}.");
        }
    }

    /// <summary>Rejects a direction that is not one of the four cardinals.</summary>
    /// <param name="direction">The direction to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the direction.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="direction"/> is not a cardinal direction.</exception>
    public static void CardinalDirection(Direction direction, string parameterName)
    {
        if (!direction.IsCardinal())
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                direction,
                "A move command needs one of the four cardinal directions.");
        }
    }

    /// <summary>Rejects an empty map identity.</summary>
    /// <param name="map">The map identity to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the identity.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="map"/> is empty.</exception>
    public static void NonEmpty(MapId map, string parameterName)
    {
        if (map.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(parameterName, map, "The map identity must not be empty.");
        }
    }

    /// <summary>Rejects an empty content identity.</summary>
    /// <typeparam name="T">The content definition kind the identity belongs to.</typeparam>
    /// <param name="content">The content identity to validate.</param>
    /// <param name="parameterName">The name of the parameter that carries the identity.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="content"/> is empty.</exception>
    public static void NonEmpty<T>(ContentId<T> content, string parameterName)
    {
        if (content.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                content,
                $"The {typeof(T).Name} identity must not be empty.");
        }
    }
}
