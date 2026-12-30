using System.Text;

namespace CryBits.Server.Admin.Reports;

/// <summary>Shortens a message to fit the administrative wire result.</summary>
internal static class AdminText
{
    /// <summary>Returns the longest prefix of <paramref name="text"/> that fits in <paramref name="maxBytes"/> UTF-8 bytes.</summary>
    /// <param name="text">The text.</param>
    /// <param name="maxBytes">The byte limit.</param>
    /// <returns>The original text when it fits, or a prefix with an ellipsis.</returns>
    public static string Fit(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        if (maxBytes <= 3)
        {
            return Clamp(text, Math.Max(0, maxBytes));
        }

        return Clamp(text, maxBytes - 3) + "...";
    }

    /// <summary>Returns the longest prefix of <paramref name="text"/> that fits in <paramref name="maxBytes"/> UTF-8 bytes.</summary>
    /// <param name="text">The text.</param>
    /// <param name="maxBytes">The byte limit.</param>
    /// <returns>The original text when it fits, or its longest valid UTF-8 prefix.</returns>
    public static string Clamp(string text, int maxBytes)
    {
        if (maxBytes <= 0)
        {
            return string.Empty;
        }

        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        var bytes = 0;
        var length = 0;
        while (length < text.Length)
        {
            var width = char.IsHighSurrogate(text[length]) && length + 1 < text.Length ? 2 : 1;
            var next = Encoding.UTF8.GetByteCount(text.AsSpan(length, width));
            if (bytes + next > maxBytes)
            {
                break;
            }

            bytes += next;
            length += width;
        }

        return text[..length];
    }
}
