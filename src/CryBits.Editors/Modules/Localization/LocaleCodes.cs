using System.Text.RegularExpressions;

namespace CryBits.Editors.Modules.Localization;

/// <summary>
/// Checks and normalizes the locale codes an author types, such as <c>en</c> or <c>pt-BR</c>.
/// </summary>
/// <remarks>
/// A locale code becomes a file name, so two spellings of one language must not produce two tables.
/// </remarks>
internal static partial class LocaleCodes
{
    /// <summary>Normalizes the casing of a code made of a language and optional <c>-</c> separated parts.</summary>
    public static bool TryCanonicalize(string text, out string code)
    {
        code = string.Empty;
        if (!Pattern().IsMatch(text))
        {
            return false;
        }

        string[] parts = text.ToLowerInvariant().Split('-');
        for (var index = 1; index < parts.Length; index++)
        {
            parts[index] = parts[index].Length switch
            {
                2 => parts[index].ToUpperInvariant(),
                4 => char.ToUpperInvariant(parts[index][0]) + parts[index][1..],
                _ => parts[index],
            };
        }

        code = string.Join('-', parts);
        // Windows cannot create a file with a device name.
        return code is not ("con" or "prn" or "aux" or "nul");
    }

    [GeneratedRegex(@"^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
