using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>Reads and writes the JSON file of one module definition.</summary>
/// <remarks>
/// The shape matches the runtime reader's camelCase fields and rejects unknown fields, so a typo in a
/// module definition file is reported where it is, not silently ignored.
/// </remarks>
internal static class ModuleDefinitionJson
{
    internal static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new ContentIdConverterFactory(),
            new LocalizationKeyConverter(),
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
        },
    };

    internal static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new ContentIdConverterFactory(),
            new LocalizationKeyConverter(),
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
        },
    };

    /// <summary>Reads one module definition file.</summary>
    internal static object? Read(
        string path,
        string relative,
        Type definitionType,
        List<string> errors)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors.Add($"{relative}: {exception.Message}");
            return null;
        }

        try
        {
            var definition = JsonSerializer.Deserialize(bytes, definitionType, ReadOptions);
            if (definition is null)
            {
                errors.Add($"{relative}: the file holds no definition object.");
            }

            return definition;
        }
        catch (JsonException exception)
        {
            errors.Add($"{relative}: {exception.Message}");
            return null;
        }
        catch (NotSupportedException exception)
        {
            errors.Add($"{relative}: {exception.Message}");
            return null;
        }
    }

    /// <summary>Returns the authoring JSON object of a definition.</summary>
    internal static JsonObject ToJsonObject(object definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return JsonSerializer.SerializeToNode(definition, definition.GetType(), WriteOptions) as JsonObject
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"'{definition.GetType().Name}' did not serialize to a JSON object."));
    }

    /// <summary>Returns the validation problems a definition reports, if it validates itself.</summary>
    internal static IEnumerable<string> Validate(object definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var validate = definition.GetType()
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(static method =>
                string.Equals(method.Name, "Validate", StringComparison.Ordinal) &&
                method.GetParameters().Length == 0 &&
                typeof(IEnumerable<string>).IsAssignableFrom(method.ReturnType));
        if (validate is null)
        {
            return [];
        }

        try
        {
            return validate.Invoke(definition, null) is IEnumerable<string> problems ? problems.ToArray() : [];
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            return [exception.InnerException.Message];
        }
    }

    private sealed class LocalizationKeyConverter : JsonConverter<LocalizationKey>
    {
        public override LocalizationKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(reader.GetString());

        public override void Write(Utf8JsonWriter writer, LocalizationKey value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }

    private sealed class ContentIdConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(ContentId<>);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(
                typeof(ContentIdConverter<>).MakeGenericType(typeToConvert.GetGenericArguments()))!;

        private sealed class ContentIdConverter<T> : JsonConverter<ContentId<T>>
        {
            public override ContentId<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                reader.TryGetGuid(out var id)
                    ? new ContentId<T>(id)
                    : throw new JsonException("An id must be a UUID, such as 0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b.");

            public override void Write(Utf8JsonWriter writer, ContentId<T> value, JsonSerializerOptions options) =>
                writer.WriteStringValue(value.Value);

            public override ContentId<T> ReadAsPropertyName(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options) =>
                Guid.TryParse(reader.GetString(), out var id)
                    ? new ContentId<T>(id)
                    : throw new JsonException("A key must be a UUID.");

            public override void WriteAsPropertyName(
                Utf8JsonWriter writer,
                ContentId<T> value,
                JsonSerializerOptions options) => writer.WritePropertyName(value.Value.ToString());
        }
    }
}
