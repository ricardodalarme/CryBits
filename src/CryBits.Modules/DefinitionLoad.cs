using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Modules;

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

            CheckReferences(file, definition);
        }

        return _errors.Count == 0 ? _set : throw new ModuleException(string.Join(Environment.NewLine, _errors));
    }

    private void CheckReferences(string file, object definition)
    {
        foreach (var property in definition.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.Name == "Id" || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var value = property.GetValue(definition);
            if (value is string || (value is null))
            {
                continue;
            }

            // A list of references is checked entry by entry; a default ImmutableArray has none.
            var values = value is IEnumerable list
                ? property.PropertyType.IsValueType && value.Equals(Activator.CreateInstance(property.PropertyType))
                    ? []
                    : list.Cast<object?>()
                : [value];

            foreach (var reference in values)
            {
                var type = reference?.GetType();
                if (type is { IsGenericType: true } && type.GetGenericTypeDefinition() == typeof(ContentId<>)
                    && _exists.TryGetValue(type.GetGenericArguments()[0], out var exists))
                {
                    var id = (Guid)type.GetProperty(nameof(ContentId<ItemDefinition>.Value))!.GetValue(reference)!;
                    if (!exists(id))
                    {
                        _errors.Add(
                            $"{file}: field '{JsonNamingPolicy.CamelCase.ConvertName(property.Name)}' refers to "
                            + $"{type.GetGenericArguments()[0].Name} {id}, which does not exist.");
                    }
                }
            }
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
        }
    }
}
