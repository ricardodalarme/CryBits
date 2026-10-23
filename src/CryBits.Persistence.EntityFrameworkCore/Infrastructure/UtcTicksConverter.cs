using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CryBits.Persistence.EntityFrameworkCore.Infrastructure;

/// <summary>
/// Stores a UTC timestamp as integer UTC ticks.
/// </summary>
/// <remarks>
/// SQLite cannot compare or order a <see cref="DateTimeOffset"/> column in SQL, so the provider maps
/// timestamps to integer UTC ticks. Ticks sort chronologically, keep full precision, and make retry
/// eligibility a plain integer comparison. PostgreSQL keeps a native <c>timestamptz</c>.
/// </remarks>
internal sealed class UtcTicksConverter : ValueConverter<DateTimeOffset, long>
{
    /// <summary>Creates the converter.</summary>
    public UtcTicksConverter()
        : base(value => value.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero))
    {
    }
}

/// <summary>
/// Stores a nullable UTC timestamp as nullable integer UTC ticks.
/// </summary>
internal sealed class NullableUtcTicksConverter : ValueConverter<DateTimeOffset?, long?>
{
    /// <summary>Creates the converter.</summary>
    public NullableUtcTicksConverter()
        : base(
            value => value.HasValue ? value.Value.UtcTicks : null,
            ticks => ticks.HasValue ? new DateTimeOffset(ticks.Value, TimeSpan.Zero) : null)
    {
    }
}
