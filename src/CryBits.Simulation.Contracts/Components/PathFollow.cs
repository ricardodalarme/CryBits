using CryBits.Core.Math;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// A queued walking path of at most <see cref="Capacity"/> cardinal steps.
/// </summary>
/// <remarks>
/// <para>
/// Two bits per step pack the whole path into two <see cref="ulong"/> values, so the component stays
/// small, unmanaged, and allocation free. Steps are stored in traversal order:
/// <see cref="Length"/> steps are valid, starting at <see cref="Index"/>.
/// </para>
/// <para>
/// The two-bit encoding covers the four cardinal <see cref="Direction"/> values. <see cref="Direction.None"/>
/// is not a legal step and is rejected by <see cref="WithPath"/>.
/// </para>
/// <para>
/// The component is server-only: a client predicts steps from the replicated <see cref="Position"/> and
/// <see cref="Movement"/> state instead of receiving a path.
/// </para>
/// </remarks>
public readonly record struct PathFollow
{
    /// <summary>The maximum number of steps a path can hold.</summary>
    public const int Capacity = 64;

    private const int BitsPerStep = 2;
    private const int StepsPerWord = 32;
    private const int StepShiftMask = StepsPerWord - 1;
    private const ulong StepMask = 0b11;

    private readonly ulong _steps0;
    private readonly ulong _steps1;
    private readonly byte _length;
    private readonly byte _index;

    /// <summary>Creates a path from its packed representation.</summary>
    /// <param name="steps0">The packed steps 0 to 31, two bits each.</param>
    /// <param name="steps1">The packed steps 32 to 63, two bits each.</param>
    /// <param name="length">The number of valid steps, from 0 to <see cref="Capacity"/>.</param>
    /// <param name="index">The index of the next step to consume, from 0 to <paramref name="length"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="length"/> exceeds <see cref="Capacity"/>, or <paramref name="index"/> exceeds
    /// <paramref name="length"/>.
    /// </exception>
    /// <remarks>
    /// The constructor does not scrub bits beyond <paramref name="length"/>; use <see cref="WithPath"/>
    /// to build a path from directions. The packed words are accepted as-is so a decoded path can be
    /// restored without re-encoding.
    /// </remarks>
    public PathFollow(ulong steps0, ulong steps1, byte length, byte index)
    {
        if (length > Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(length),
                length,
                $"A path cannot hold more than {Capacity} steps.");
        }

        if (index > length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"The next step index cannot exceed the path length of {length}.");
        }

        _steps0 = steps0;
        _steps1 = steps1;
        _length = length;
        _index = index;
    }

    /// <summary>Gets the empty path. It is already complete.</summary>
    public static PathFollow Empty => default;

    /// <summary>Gets the packed steps 0 to 31.</summary>
    public ulong Steps0 => _steps0;

    /// <summary>Gets the packed steps 32 to 63.</summary>
    public ulong Steps1 => _steps1;

    /// <summary>Gets the number of steps in the path.</summary>
    public byte Length => _length;

    /// <summary>Gets the index of the next step to consume.</summary>
    public byte Index => _index;

    /// <summary>Gets the number of steps that have not been consumed yet.</summary>
    public int Remaining => _length - _index;

    /// <summary>Gets a value indicating whether every step has been consumed or the path is empty.</summary>
    public bool IsComplete => _index >= _length;

    /// <summary>Gets the direction of one step.</summary>
    /// <param name="step">The zero-based step index, which must be smaller than <see cref="Length"/>.</param>
    /// <returns>The direction of the step.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="step"/> is negative or not smaller than <see cref="Length"/>.
    /// </exception>
    public Direction GetStep(int step)
    {
        if ((uint)step >= _length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(step),
                step,
                $"The path only holds {_length} step(s).");
        }

        var word = step < StepsPerWord ? _steps0 : _steps1;
        var shift = (step & StepShiftMask) * BitsPerStep;
        var code = (int)((word >> shift) & StepMask);

        return (Direction)(code + 1);
    }

    /// <summary>Replaces the path and rewinds it to its first step.</summary>
    /// <param name="path">The directions to store, in traversal order.</param>
    /// <returns>A new component holding <paramref name="path"/>.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> holds more than <see cref="Capacity"/> steps or contains a direction
    /// that is not one of the four cardinal directions.
    /// </exception>
    public PathFollow WithPath(ReadOnlySpan<Direction> path)
    {
        if (path.Length > Capacity)
        {
            throw new ArgumentException(
                $"A path cannot hold more than {Capacity} steps, but {path.Length} were supplied.",
                nameof(path));
        }

        var steps0 = 0UL;
        var steps1 = 0UL;

        for (var step = 0; step < path.Length; step++)
        {
            var direction = path[step];
            if (direction is < Direction.Up or > Direction.Left)
            {
                throw new ArgumentException(
                    $"A path step must be a cardinal direction, but step {step} is {direction}.",
                    nameof(path));
            }

            var code = (ulong)((int)direction - 1);
            var shift = (step & StepShiftMask) * BitsPerStep;

            if (step < StepsPerWord)
            {
                steps0 |= code << shift;
            }
            else
            {
                steps1 |= code << shift;
            }
        }

        return new PathFollow(steps0, steps1, (byte)path.Length, 0);
    }

    /// <summary>Consumes the current step.</summary>
    /// <returns>A new component pointing at the next step, or this value when it is already complete.</returns>
    public PathFollow Advance() => IsComplete
        ? this
        : new PathFollow(_steps0, _steps1, _length, (byte)(_index + 1));
}
