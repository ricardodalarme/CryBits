using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Rules;
using CryBits.Content.Serialization;

namespace CryBits.Content.Reading;

/// <summary>
/// The JSON form of the game rules: <see cref="GameRules"/> itself, in <c>rules.json</c> and in a bundle.
/// A new rule number is a property of its record and nothing else.
/// </summary>
public static class RulesJson
{
    // Every constructor value of a rule record must be written; the others fall back to the record's default.
    private static readonly JsonSerializerOptions Options = new(ContentJson.Options())
    {
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>The rules as an object; values a new record already holds are left out.</summary>
    /// <param name="rules">The rules.</param>
    public static JsonObject Write(GameRules rules) => JsonSerializer.SerializeToNode(rules, Options)!.AsObject();

    /// <summary>The rules as bytes.</summary>
    /// <param name="rules">The rules.</param>
    public static byte[] WriteBytes(GameRules rules) => JsonSerializer.SerializeToUtf8Bytes(rules, Options);

    /// <summary>Reads what <see cref="Write"/> wrote.</summary>
    /// <param name="rules">The object.</param>
    /// <exception cref="JsonException">A field is unknown, missing or of the wrong type.</exception>
    /// <exception cref="ArgumentException">A value is out of range.</exception>
    public static GameRules Read(JsonObject rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Deserialize<GameRules>(Options);
    }

    /// <summary>Reads what <see cref="WriteBytes"/> wrote.</summary>
    /// <param name="json">The bytes.</param>
    /// <exception cref="JsonException">The text is not the rules.</exception>
    /// <exception cref="ArgumentException">A value is out of range.</exception>
    public static GameRules Read(ReadOnlySpan<byte> json) => JsonSerializer.Deserialize<GameRules>(json, Options);
}
