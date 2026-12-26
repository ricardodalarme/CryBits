using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Reads and validates the primitive values of an authoring document.
/// </summary>
/// <remarks>
/// Every helper reports a diagnostic and returns a safe fallback instead of throwing, so one malformed
/// field never hides the rest of the document. Names are matched ordinally ignoring case, never
/// numerically, so a typo cannot silently become an enum value.
/// </remarks>
internal static class AuthoringValues
{
    /// <summary>Parses a required canonical UUID.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="text">The authored text.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The identity, or <see cref="Guid.Empty"/> when missing or malformed.</returns>
    internal static System.Guid RequiredGuid(
        CompileDiagnosticBag diagnostics,
        string? text,
        string source,
        string field)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidId,
                FormattableString.Invariant($"The field '{field}' requires a UUID."),
                source,
                FormattableString.Invariant($"Add a canonical UUID to '{field}'."));
            return System.Guid.Empty;
        }

        if (System.Guid.TryParseExact(text, "D", out var value) && value != System.Guid.Empty)
        {
            return value;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidId,
            FormattableString.Invariant($"The field '{field}' is not a canonical non-empty UUID: '{text}'."),
            source,
            FormattableString.Invariant($"Use the lowercase 8-4-4-4-12 form in '{field}'."));
        return System.Guid.Empty;
    }

    /// <summary>Parses an optional UUID, returning <see langword="null"/> when the field is absent.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="text">The authored text.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The identity, or <see langword="null"/> when absent.</returns>
    internal static System.Guid? OptionalGuid(
        CompileDiagnosticBag diagnostics,
        string? text,
        string source,
        string field)
    {
        if (text is null)
        {
            return null;
        }

        var value = RequiredGuid(diagnostics, text, source, field);
        return value == System.Guid.Empty ? null : value;
    }

    /// <summary>Reads a required invariant string.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="text">The authored text.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The text, or the empty string when absent.</returns>
    internal static string Text(
        CompileDiagnosticBag diagnostics,
        string? text,
        string source,
        string field)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"The field '{field}' is required."),
            source,
            FormattableString.Invariant($"Set '{field}' to a non-empty value."));
        return string.Empty;
    }

    /// <summary>Reads an optional invariant string.</summary>
    /// <param name="text">The authored text.</param>
    /// <returns>The text, or <see langword="null"/> when absent or whitespace.</returns>
    internal static string? OptionalText(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>Reads a required integer.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="value">The authored value.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The value, or zero when absent.</returns>
    internal static int Int(
        CompileDiagnosticBag diagnostics,
        int? value,
        string source,
        string field)
    {
        if (value is { } present)
        {
            return present;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"The field '{field}' requires an integer."),
            source,
            FormattableString.Invariant($"Set '{field}' to an integer."));
        return 0;
    }

    /// <summary>Reads a required 64-bit integer.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="value">The authored value.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The value, or zero when absent.</returns>
    internal static long Long(
        CompileDiagnosticBag diagnostics,
        long? value,
        string source,
        string field)
    {
        if (value is { } present)
        {
            return present;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"The field '{field}' requires an integer."),
            source,
            FormattableString.Invariant($"Set '{field}' to an integer."));
        return 0;
    }

    /// <summary>Reads a required boolean.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="value">The authored value.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The value, or <see langword="false"/> when absent.</returns>
    internal static bool Bool(
        CompileDiagnosticBag diagnostics,
        bool? value,
        string source,
        string field)
    {
        if (value is { } present)
        {
            return present;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"The field '{field}' requires a boolean."),
            source,
            FormattableString.Invariant($"Set '{field}' to true or false."));
        return false;
    }

    /// <summary>Parses a required named enum value.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="text">The authored text.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The parsed value, or the enum default when absent or unknown.</returns>
    internal static TEnum Enum<TEnum>(
        CompileDiagnosticBag diagnostics,
        string? text,
        string source,
        string field)
        where TEnum : struct, System.Enum
    {
        if (TryParseEnum<TEnum>(text, out var value))
        {
            return value;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.UnknownEnum,
            FormattableString.Invariant(
                $"The field '{field}' holds '{text ?? "<missing>"}', which the content model does not define."),
            source,
            FormattableString.Invariant(
                $"Use one of: {string.Join(", ", System.Enum.GetNames<TEnum>())}."));
        return default;
    }

    /// <summary>Attempts to parse a named enum value ordinally, ignoring case.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="text">The authored text.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns><see langword="true"/> when the text names a defined value.</returns>
    internal static bool TryParseEnum<TEnum>(string? text, out TEnum value)
        where TEnum : struct, System.Enum
    {
        if (!string.IsNullOrEmpty(text))
        {
            foreach (var name in System.Enum.GetNames<TEnum>())
            {
                if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
                {
                    value = System.Enum.Parse<TEnum>(name);
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>Parses an optional named enum value.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="text">The authored text.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The parsed value, or <see langword="null"/> when absent or unknown.</returns>
    internal static TEnum? OptionalEnum<TEnum>(
        CompileDiagnosticBag diagnostics,
        string? text,
        string source,
        string field)
        where TEnum : struct, System.Enum
    {
        if (text is null)
        {
            return null;
        }

        if (TryParseEnum<TEnum>(text, out var value))
        {
            return value;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.UnknownEnum,
            FormattableString.Invariant(
                $"The field '{field}' holds '{text}', which the content model does not define."),
            source,
            FormattableString.Invariant(
                $"Use one of: {string.Join(", ", System.Enum.GetNames<TEnum>())}, or omit the field."));
        return null;
    }

    /// <summary>Builds a content identity from a parsed UUID.</summary>
    /// <typeparam name="T">The definition marker type.</typeparam>
    /// <param name="value">The parsed UUID.</param>
    /// <returns>The typed identity.</returns>
    internal static ContentId<T> Content<T>(System.Guid value) => new(value);

    internal static LookTint MapColor(CompileDiagnosticBag diagnostics, ColorDto? dto, string source) =>
        dto is null
            ? LookTint.White
            : new LookTint(
                MapColorChannel(diagnostics, dto.R, source, "color.r"),
                MapColorChannel(diagnostics, dto.G, source, "color.g"),
                MapColorChannel(diagnostics, dto.B, source, "color.b"),
                dto.A is null ? (byte)255 : MapColorChannel(diagnostics, dto.A, source, "color.a"));

    private static byte MapColorChannel(
        CompileDiagnosticBag diagnostics,
        int? value,
        string source,
        string field)
    {
        var channel = AuthoringValues.Int(diagnostics, value, source, field);
        if (channel is < 0 or > 255)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The colour channel '{field}' must be between 0 and 255, but it is {channel}."),
                source,
                "Use a value from 0 through 255.");
            return 0;
        }

        return (byte)channel;
    }
}
