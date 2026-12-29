namespace CryBits.Persistence.Records;

/// <summary>
/// Shared shape validation for durable records.
/// </summary>
/// <remarks>
/// Invalid record shape is a programming error, so these helpers throw instead of returning a
/// <see cref="Core.Results.Result"/>. Expected storage outcomes use result values.
/// </remarks>
internal static class ModelValidation
{
    /// <summary>Requires a non-empty identity.</summary>
    /// <param name="value">The identity to check.</param>
    /// <param name="parameterName">The constructor parameter name.</param>
    /// <returns>The unchanged identity.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty.</exception>
    public static Guid RequireId(Guid value, string parameterName) =>
        value == Guid.Empty
            ? throw new ArgumentException("A durable identity must not be empty.", parameterName)
            : value;

    /// <summary>Requires an absent or non-empty optional identity.</summary>
    /// <param name="value">The optional identity to check.</param>
    /// <param name="parameterName">The constructor parameter name.</param>
    /// <returns>The unchanged optional identity.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is <see cref="Guid.Empty"/>.</exception>
    public static Guid? OptionalId(Guid? value, string parameterName) =>
        value == Guid.Empty
            ? throw new ArgumentException("An optional durable identity must be null or non-empty.", parameterName)
            : value;

    /// <summary>Requires non-blank text.</summary>
    /// <param name="value">The text to check.</param>
    /// <param name="parameterName">The constructor parameter name.</param>
    /// <returns>The unchanged text.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty or whitespace.</exception>
    public static string RequireText(string value, string parameterName) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("A durable text value must not be empty.", parameterName)
            : value;

    /// <summary>Requires absent or non-blank optional text.</summary>
    /// <param name="value">The text to check.</param>
    /// <param name="parameterName">The constructor parameter name.</param>
    /// <returns>The unchanged optional text.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty or whitespace.</exception>
    public static string? OptionalText(string? value, string parameterName) =>
        value is not null && string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("A durable optional text value must be null or non-empty.", parameterName)
            : value;

    /// <summary>Requires absent or non-blank optional text within a length bound.</summary>
    /// <param name="value">The text to check.</param>
    /// <param name="parameterName">The constructor parameter name.</param>
    /// <param name="maxLength">The largest accepted length.</param>
    /// <returns>The unchanged optional text.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="value"/> is empty, whitespace, or longer than <paramref name="maxLength"/>.
    /// </exception>
    public static string? OptionalText(string? value, string parameterName, int maxLength)
    {
        var checkedValue = OptionalText(value, parameterName);
        return checkedValue is not null && checkedValue.Length > maxLength
            ? throw new ArgumentException(
                $"A durable optional text value must not exceed {maxLength} characters.",
                parameterName
            )
            : checkedValue;
    }
}
