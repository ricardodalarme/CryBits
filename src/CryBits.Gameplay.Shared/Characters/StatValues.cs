using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Gameplay.Shared.Components;
using CryBits.Gameplay.Shared.Progression;

namespace CryBits.Gameplay.Shared.Characters;

/// <summary>
/// The allocated points of every content-defined stat, stored inline by catalog index.
/// </summary>
/// <remarks>
/// The engine's five built-in attributes live in their own fields of <see cref="ProgressionState"/>. A
/// content-defined stat such as Luck or Stamina lives here at its index in the game's stat catalog. The
/// buffer is fixed capacity so the component stays unmanaged; saves store stat keys, not these indexes.
/// </remarks>
public readonly struct StatValues : IEquatable<StatValues>
{
    /// <summary>The number of content-defined stats a character can hold.</summary>
    public const int Capacity = 32;

    private readonly StatValueBuffer _values;

    private StatValues(StatValueBuffer values)
    {
        _values = values;
    }

    /// <summary>Gets the all-zero values.</summary>
    public static StatValues Zero => default;

    /// <summary>Gets a read-only view over every value, in catalog order.</summary>
    public ReadOnlySpan<int> Values => _values.AsReadOnlySpan();

    /// <summary>Gets one value by catalog index.</summary>
    /// <param name="index">The zero-based catalog index.</param>
    /// <returns>The value at that index.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the capacity.</exception>
    public int Get(int index)
    {
        Validate(index);
        return _values[index];
    }

    /// <summary>Returns new values with one index replaced.</summary>
    /// <param name="index">The zero-based catalog index.</param>
    /// <param name="value">The value to store.</param>
    /// <returns>New values; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the capacity.</exception>
    public StatValues With(int index, int value)
    {
        Validate(index);
        var copy = _values;
        copy[index] = value;
        return new StatValues(copy);
    }

    /// <summary>Returns <see langword="true"/> when every value is zero.</summary>
    public bool IsZero
    {
        get
        {
            var values = Values;
            for (var index = 0; index < values.Length; index++)
            {
                if (values[index] != 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Compares two value sets element by element.</summary>
    /// <param name="other">The values to compare with.</param>
    /// <returns><see langword="true"/> when every value matches.</returns>
    public bool Equals(StatValues other) => Values.SequenceEqual(other.Values);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StatValues other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => ComponentValueHash.HashInts(Values);

    /// <summary>Compares two value sets for equality.</summary>
    public static bool operator ==(StatValues left, StatValues right) => left.Equals(right);

    /// <summary>Compares two value sets for inequality.</summary>
    public static bool operator !=(StatValues left, StatValues right) => !left.Equals(right);

    private static void Validate(int index)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"A stat index must be smaller than {Capacity}."
            );
        }
    }
}

/// <summary>The inline storage behind <see cref="StatValues"/>.</summary>
[InlineArray(StatValues.Capacity)]
internal struct StatValueBuffer
{
    private int _element0;

    /// <summary>Gets a read-only span over every value.</summary>
    public readonly ReadOnlySpan<int> AsReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), StatValues.Capacity);
}
