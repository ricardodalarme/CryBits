using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Components;

namespace CryBits.Gameplay.Shared.Vitals;

/// <summary>
/// The current and maximum values of every content-defined vital pool, stored inline by catalog index.
/// </summary>
/// <remarks>
/// <para>
/// The engine's own health and mana live in <see cref="VitalPools"/>. A game adds pools such as Stamina or
/// Hunger with <c>VitalDefinition</c>; each one lives here at its index in the game's vital catalog. The
/// buffer is fixed capacity so the component stays unmanaged, and saves store vital keys, not these
/// indexes.
/// </para>
/// <para>
/// A default value has every pool at zero, which means "none defined" and is never mistaken for a live
/// pool once the spawner fills it from content.
/// </para>
/// </remarks>
// The current values are saved by vital key; the maximums come from the content.
[Component("rpg.custom_vitals", Saved = true, Version = 1, SeenBy = Audience.Owner)]
public readonly struct CustomVitals : IEquatable<CustomVitals>, ISavedForm<CustomVitals>
{
    /// <summary>The number of content-defined vital pools a character can hold.</summary>
    public const int Capacity = 14;

    private readonly VitalPoolBuffer _current;
    private readonly VitalPoolBuffer _maximum;

    private CustomVitals(VitalPoolBuffer current, VitalPoolBuffer maximum)
    {
        _current = current;
        _maximum = maximum;
    }

    /// <summary>Gets the all-zero pools.</summary>
    public static CustomVitals Zero => default;

    /// <summary>Gets a read-only view over the current values, in catalog order.</summary>
    public ReadOnlySpan<int> CurrentValues => _current.AsReadOnlySpan();

    /// <summary>Gets a read-only view over the maximum values, in catalog order.</summary>
    public ReadOnlySpan<int> MaximumValues => _maximum.AsReadOnlySpan();

    /// <summary>Gets the current value of one pool.</summary>
    /// <param name="index">The zero-based catalog index.</param>
    /// <returns>The current value.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the capacity.</exception>
    public int Current(int index)
    {
        Validate(index);
        return _current[index];
    }

    /// <summary>Gets the maximum value of one pool.</summary>
    /// <param name="index">The zero-based catalog index.</param>
    /// <returns>The maximum value.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the capacity.</exception>
    public int Maximum(int index)
    {
        Validate(index);
        return _maximum[index];
    }

    /// <summary>Returns new pools with one index replaced.</summary>
    /// <param name="index">The zero-based catalog index.</param>
    /// <param name="current">The new current value.</param>
    /// <param name="maximum">The new maximum value.</param>
    /// <returns>New pools; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the capacity.</exception>
    public CustomVitals With(int index, int current, int maximum)
    {
        Validate(index);
        var currents = _current;
        var maximums = _maximum;
        currents[index] = current;
        maximums[index] = maximum;
        return new CustomVitals(currents, maximums);
    }

    /// <summary>Returns <see langword="true"/> when every current and maximum value is zero.</summary>
    public bool IsZero
    {
        get
        {
            var currents = CurrentValues;
            var maximums = MaximumValues;
            for (var index = 0; index < Capacity; index++)
            {
                if (currents[index] != 0 || maximums[index] != 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Compares two pool sets element by element.</summary>
    /// <param name="other">The pools to compare with.</param>
    /// <returns><see langword="true"/> when every value matches.</returns>
    public bool Equals(CustomVitals other) =>
        CurrentValues.SequenceEqual(other.CurrentValues) && MaximumValues.SequenceEqual(other.MaximumValues);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is CustomVitals other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var currents = ComponentValueHash.HashInts(CurrentValues);
        var maximums = ComponentValueHash.HashInts(MaximumValues);
        return HashCode.Combine(currents, maximums);
    }

    /// <summary>Compares two pool sets for equality.</summary>
    public static bool operator ==(CustomVitals left, CustomVitals right) => left.Equals(right);

    /// <summary>Compares two pool sets for inequality.</summary>
    public static bool operator !=(CustomVitals left, CustomVitals right) => !left.Equals(right);

    private static void Validate(int index)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"A vital index must be smaller than {Capacity}."
            );
        }
    }

    /// <inheritdoc />
    public static string Save(in CustomVitals value, in SaveScope scope)
    {
        var current = new JsonObject();
        var defined = scope.Content.Definitions.Vitals.All;
        for (var index = 0; index < defined.Length && index < Capacity; index++)
        {
            current[defined[index].Key] = value.Current(index);
        }

        return new JsonObject { ["current"] = current }.ToJsonString();
    }

    /// <inheritdoc />
    public static CustomVitals Load(string data, CustomVitals current, in SaveScope scope)
    {
        var saved = SavedJson.Child(SavedJson.Object(data), "current");
        var defined = scope.Content.Definitions.Vitals.All;
        var result = current;
        for (var index = 0; index < defined.Length && index < Capacity; index++)
        {
            if (saved.ContainsKey(defined[index].Key))
            {
                var maximum = result.Maximum(index);
                var value = Math.Clamp(SavedJson.Number<int>(saved, defined[index].Key), 0, maximum);
                result = result.With(index, value, maximum);
            }
        }

        foreach (var (key, _) in saved)
        {
            var known = false;
            foreach (var vital in defined)
            {
                known |= string.Equals(vital.Key, key, StringComparison.Ordinal);
            }

            if (!known)
            {
                scope.Missing?.Invoke("vital", key);
            }
        }

        return result;
    }
}

/// <summary>The inline storage behind one side of <see cref="CustomVitals"/>.</summary>
[InlineArray(CustomVitals.Capacity)]
internal struct VitalPoolBuffer
{
    private int _element0;

    /// <summary>Gets a read-only span over every value.</summary>
    public readonly ReadOnlySpan<int> AsReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), CustomVitals.Capacity);
}
