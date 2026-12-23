using System.Text.Json;
using System.Text.Json.Serialization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Modules;

/// <summary>One pass over the module definition files of a game folder.</summary>
internal sealed class DefinitionLoad(string gameFolder, DefinitionSet content)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new ContentIdConverter(), new LocalizationKeyConverter(), new JsonStringEnumConverter() },
    };

    private readonly List<string> _errors = [];
    private readonly List<(string File, object Definition)> _loaded = [];
    private DefinitionSet _set = content;

    public void Read<T>(string name)
        where T : Definition<T>
    {
        var folder = Path.Combine(gameFolder, "definitions", name);
        var definitions = new Dictionary<ContentId<T>, T>();
        var files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)
            : Enumerable.Empty<string>();

        foreach (var path in files)
        {
            var file = $"definitions/{name}/{Path.GetFileName(path)}";
            try
            {
                var definition = JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Options)
                    ?? throw new JsonException("The file holds no object.");
                if (definition.Id.IsEmpty)
                {
                    _errors.Add($"{file}: field 'id' is empty. Give it a new UUID.");
                }
                else if (!definitions.TryAdd(definition.Id, definition))
                {
                    _errors.Add($"{file}: field 'id' repeats the id of another file. Give it a new UUID.");
                }
                else
                {
                    _loaded.Add((file, definition));
                }
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
            {
                _errors.Add($"{file}: {error.Message}");
            }
        }

        _set = _set.With(new DefinitionCatalog<T>(definitions.Values));
    }

    /// <summary>Checks rules and references once every catalog is read.</summary>
    public DefinitionSet Complete()
    {
        foreach (var (file, definition) in _loaded)
        {
            if (definition is IValidatedDefinition validated)
            {
                _errors.AddRange(validated.Validate().Select(problem => $"{file}: {problem}"));
            }

            _errors.AddRange(ModuleReferences.FindMissing(definition, _set).Select(missing =>
                $"{file}: field '{missing.Field}' refers to {missing.Target.Name} {missing.Id}, which does not exist."));
        }

        return _errors.Count == 0 ? _set : throw new ModuleException(string.Join(Environment.NewLine, _errors));
    }

    private sealed class LocalizationKeyConverter : JsonConverter<LocalizationKey>
    {
        public override LocalizationKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(reader.GetString());

        public override void Write(Utf8JsonWriter writer, LocalizationKey value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }

    private sealed class ContentIdConverter : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(ContentId<>);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert.GetGenericArguments()))!;

        private sealed class Converter<T> : JsonConverter<ContentId<T>>
        {
            public override ContentId<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                reader.TryGetGuid(out var id)
                    ? new ContentId<T>(id)
                    : throw new JsonException("An id must be a UUID, such as 0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b.");

            public override void Write(Utf8JsonWriter writer, ContentId<T> value, JsonSerializerOptions options) =>
                writer.WriteStringValue(value.Value);

            // An id can also be the key of a dictionary.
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
