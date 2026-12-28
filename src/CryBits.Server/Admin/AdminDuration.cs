using System.Globalization;

namespace CryBits.Server.Admin;

/// <summary>Parses the short duration tokens staff type, such as <c>30m</c>, <c>12h</c> or <c>3d</c>.</summary>
internal static class AdminDuration
{
    /// <summary>Parses one duration token.</summary>
    /// <param name="text">The token.</param>
    /// <param name="duration">The positive duration when parsed.</param>
    /// <returns><see langword="true"/> when the token is a positive whole number followed by m, h or d.</returns>
    public static bool TryParse(string? text, out TimeSpan duration)
    {
        duration = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var token = text.Trim().ToLowerInvariant();
        if (token.Length < 2)
        {
            return false;
        }

        var unit = token[^1];
        if (
            unit is not ('m' or 'h' or 'd')
            || !long.TryParse(token[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0
            || amount > 1_000_000
        )
        {
            return false;
        }

        try
        {
            duration = unit switch
            {
                'm' => TimeSpan.FromMinutes(amount),
                'h' => TimeSpan.FromHours(amount),
                _ => TimeSpan.FromDays(amount),
            };
        }
        catch (OverflowException)
        {
            duration = default;
            return false;
        }

        return duration > TimeSpan.Zero;
    }
}
