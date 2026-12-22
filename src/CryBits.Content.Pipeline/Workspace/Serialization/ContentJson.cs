using System.Text.Json;
using System.Text.Json.Serialization;
using CryBits.Content.Localization;
using CryBits.Core.Hashing;

namespace CryBits.Content.Pipeline.Workspace.Serialization;

/// <summary>
/// The canonical JSON settings used by the content service for edit logs and reports.
/// </summary>
/// <remarks>
/// The settings are culture-invariant, use camelCase names, and add converters for the two content
/// value types that are not plain JSON scalars: <see cref="LocalizationKey"/> and
/// <see cref="ContentHash"/>. Definitions, rules, map structure values, and sparse tile attributes
/// already round-trip through their public constructors.
/// </remarks>
public static class ContentJson
{
    /// <summary>The shared serializer options.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Serializes a value to canonical JSON.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="value">The value to serialize.</param>
    /// <returns>The JSON text.</returns>
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>Deserializes canonical JSON.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="json">The JSON text.</param>
    /// <returns>The value.</returns>
    /// <exception cref="JsonException">The text is not valid for the type.</exception>
    public static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options)
        ?? throw new JsonException("The content JSON payload is the literal null.");

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            // PascalCase matches the positional record constructors of the content model exactly;
            // a naming policy would leave a get-only struct such as GameRules at its default value.
            PropertyNamingPolicy = null,
            PropertyNameCaseInsensitive = true,
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };

        options.Converters.Add(new LocalizationKeyConverter());
        options.Converters.Add(new ContentHashConverter());
        return options;
    }

    private sealed class LocalizationKeyConverter : JsonConverter<LocalizationKey>
    {
        public override LocalizationKey Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options) =>
            new(reader.GetString());

        public override void Write(
            Utf8JsonWriter writer,
            LocalizationKey value,
            JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }

    private sealed class ContentHashConverter : JsonConverter<ContentHash>
    {
        public override ContentHash Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options) =>
            ContentHash.Parse(reader.GetString() ?? string.Empty);

        public override void Write(
            Utf8JsonWriter writer,
            ContentHash value,
            JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToHex());
    }
}
