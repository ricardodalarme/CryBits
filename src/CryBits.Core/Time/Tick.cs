namespace CryBits.Core.Time;

/// <summary>
/// A monotonic simulation tick. Ticks are the only unit of authoritative simulation time.
/// </summary>
public readonly record struct Tick(long Value) : IComparable<Tick>
{
    /// <summary>The first tick of a simulation.</summary>
    public static readonly Tick Zero = new(0);

    /// <summary>The next tick.</summary>
    public Tick Next => new(Value + 1);

    /// <summary>The previous tick. Throws when called on <see cref="Zero"/>.</summary>
    public Tick Previous =>
        Value > 0 ? new(Value - 1) : throw new InvalidOperationException("Tick zero has no previous tick.");

    /// <inheritdoc />
    public int CompareTo(Tick other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => $"tick:{Value}";
}
