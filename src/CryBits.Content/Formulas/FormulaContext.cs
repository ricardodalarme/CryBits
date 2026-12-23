namespace CryBits.Content.Formulas;

/// <summary>
/// A syntax or limit error found while parsing a <see cref="Formula"/>, pointing at the exact span
/// in the source text so editor forms can highlight the offending token.
/// </summary>
/// <param name="Code">A stable machine-readable error code.</param>
/// <param name="Message">A human-readable explanation of the problem.</param>
/// <param name="Position">The zero-based character offset in the formula text where the error starts.</param>
/// <param name="Length">The number of characters covered by the offending token (at least 0).</param>
public readonly record struct FormulaError(string Code, string Message, int Position, int Length);

/// <summary>
/// The outcome of evaluating a compiled <see cref="Formula"/>.
/// </summary>
/// <param name="Value">The whole-number result, saturated at <see cref="long"/> bounds.</param>
/// <param name="DividedByZero">
/// <see langword="true"/> when a division or remainder had a zero divisor and yielded zero with a warning.
/// </param>
public readonly record struct FormulaEvaluation(long Value, bool DividedByZero)
{
    /// <summary>Returns <see cref="Value"/> clamped to the signed 32-bit integer range.</summary>
    public int AsInt32() =>
        Value > int.MaxValue ? int.MaxValue : Value < int.MinValue ? int.MinValue : (int)Value;
}

/// <summary>
/// Resolves a dotted identifier (such as <c>strength</c> or <c>target.defense</c>) to an integer value.
/// </summary>
/// <param name="identifier">The identifier span from the compiled formula.</param>
/// <param name="value">The resolved integer value when found.</param>
/// <returns><see langword="true"/> when the identifier is known; otherwise <see langword="false"/>.</returns>
public delegate bool FormulaValueResolver(ReadOnlySpan<char> identifier, out long value);

/// <summary>
/// Produces a deterministic integer in the inclusive range <c>[minInclusive, maxInclusive]</c>.
/// </summary>
/// <param name="minInclusive">The lower bound (inclusive).</param>
/// <param name="maxInclusive">The upper bound (inclusive, guaranteed &gt;= <paramref name="minInclusive"/>).</param>
/// <returns>A seeded whole number inside the requested range.</returns>
public delegate long FormulaRandomProvider(long minInclusive, long maxInclusive);

/// <summary>
/// Supplies identifier values and an optional seeded random source when evaluating a <see cref="Formula"/>.
/// </summary>
/// <remarks>
/// Kept as a <see langword="ref struct"/> so hot-path evaluation never allocates a context object.
/// </remarks>
public readonly ref struct FormulaContext
{
    private readonly FormulaValueResolver? _resolver;
    private readonly FormulaRandomProvider? _random;

    /// <summary>Creates a formula evaluation context.</summary>
    /// <param name="resolver">Resolves identifier names to integer values; unknown names evaluate to zero.</param>
    /// <param name="random">
    /// Optional seeded random provider for <c>random(min, max)</c>. When omitted, <c>random(a, b)</c>
    /// deterministically returns the midpoint <c>a + (b - a) / 2</c>.
    /// </param>
    public FormulaContext(FormulaValueResolver? resolver, FormulaRandomProvider? random = null)
    {
        _resolver = resolver;
        _random = random;
    }

    /// <summary>Creates a context backed by a dictionary of integer values.</summary>
    /// <param name="values">The lookup of identifier names to values.</param>
    /// <param name="random">Optional seeded random provider.</param>
    /// <returns>A context reading from <paramref name="values"/>.</returns>
    public static FormulaContext FromDictionary(
        IReadOnlyDictionary<string, long> values,
        FormulaRandomProvider? random = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new FormulaContext(
            (ReadOnlySpan<char> name, out long value) => values.TryGetValue(name.ToString(), out value),
            random);
    }

    /// <summary>Creates a context backed by a dictionary of 32-bit integer values.</summary>
    /// <param name="values">The lookup of identifier names to values.</param>
    /// <param name="random">Optional seeded random provider.</param>
    /// <returns>A context reading from <paramref name="values"/>.</returns>
    public static FormulaContext FromDictionary(
        IReadOnlyDictionary<string, int> values,
        FormulaRandomProvider? random = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new FormulaContext(
            (ReadOnlySpan<char> name, out long value) =>
            {
                if (values.TryGetValue(name.ToString(), out var intValue))
                {
                    value = intValue;
                    return true;
                }

                value = 0;
                return false;
            },
            random);
    }

    /// <summary>Resolves an identifier to its integer value, or zero when unknown.</summary>
    public long Resolve(ReadOnlySpan<char> identifier) =>
        _resolver is not null && _resolver(identifier, out var value) ? value : 0L;

    /// <summary>Returns a deterministic integer in the inclusive range <c>[min, max]</c>.</summary>
    public long NextRandom(long min, long max)
    {
        if (min > max)
        {
            (min, max) = (max, min);
        }

        if (min == max)
        {
            return min;
        }

        if (_random is not null)
        {
            return Math.Clamp(_random(min, max), min, max);
        }

        // Deterministic midpoint without overflow.
        return min + (long)((ulong)(max - min) / 2UL);
    }
}
