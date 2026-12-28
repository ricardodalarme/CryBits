using System.Text.Json;
using CryBits.Content.Rules;

namespace CryBits.Content.Reading;

/// <summary>Decodes the compiler's rules section: the JSON of <see cref="GameRules"/>.</summary>
internal static class RulesSectionReader
{
    /// <summary>Decodes the rules section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <returns>The decoded rule set.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a rules section.</exception>
    internal static GameRules Read(ReadOnlySpan<byte> payload)
    {
        var length = payload.Length;
        try
        {
            return RulesJson.Read(payload);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new SectionDecodeException($"The rules section is not valid: {exception.Message}", length);
        }
    }
}
