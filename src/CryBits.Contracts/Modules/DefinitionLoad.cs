using System.Collections;
using System.Reflection;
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
    private readonly Dictionary<Type, Func<Guid, bool>> _exists = new()
    {
        [typeof(ClassDefinition)] = id => content.Classes.TryGet(new(id), out _),
        [typeof(ItemDefinition)] = id => content.Items.TryGet(new(id), out _),
        [typeof(NpcDefinition)] = id => content.Npcs.TryGet(new(id), out _),
        [typeof(ShopDefinition)] = id => content.Shops.TryGet(new(id), out _),
        [typeof(TilesetDefinition)] = id => content.Tilesets.TryGet(new(id), out _),
    };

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
        _exists[typeof(T)] = id => definitions.ContainsKey(new(id));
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

            CheckReferences(file, "", definition, 0);
        }

        return _errors.Count == 0 ? _set : throw new ModuleException(string.Join(Environment.NewLine, _errors));
    }

    /// <summary>Follows every record, list and dictionary of a definition to the ids inside it.</summary>
    private void CheckReferences(string file, string path, object? value, int depth)
    {
        if (value is null or string || depth > 32)
        {
            return;
        }

        var type = value.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ContentId<>))
        {
            var target = type.GetGenericArguments()[0];
            var id = (Guid)type.GetProperty(nameof(ContentId<ItemDefinition>.Value))!.GetValue(value)!;
            if (_exists.TryGetValue(target, out var exists) && !exists(id))
            {
                _errors.Add($"{file}: field '{path}' refers to {target.Name} {id}, which does not exist.");
            }

            return;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
        {
            CheckReferences(file, $"{path} (key)", type.GetProperty("Key")!.GetValue(value), depth + 1);
            CheckReferences(file, path, type.GetProperty("Value")!.GetValue(value), depth + 1);
            return;
        }

        if (value is IEnumerable list)
        {
            // A default ImmutableArray has no entries and throws when enumerated.
            if (type.IsValueType && value.Equals(Activator.CreateInstance(type)))
            {
                return;
            }

            var index = 0;
            foreach (var item in list)
            {
                CheckReferences(file, $"{path}[{index++}]", item, depth + 1);
            }

            return;
        }

        if (type.IsPrimitive || type.IsEnum || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
        {
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length > 0 || (depth == 0 && property.Name == "Id"))
            {
                continue;
            }

            var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            CheckReferences(file, depth == 0 ? name : $"{path}.{name}", property.GetValue(value), depth + 1);
        }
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
