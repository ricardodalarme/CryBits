using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Content.Serialization;

/// <summary>
/// The JSON form of content: the records themselves. Project files and bundles are written and read with
/// these options, so a field added to a record is in the format without further code.
/// </summary>
/// <remarks>
/// Names are camel case, enums are camel case strings and flags are lists of them, ids are GUID strings,
/// colours are <c>"#RRGGBB"</c>. A constructor parameter without a default must be written, unless it is a
/// list or may be null. Any other field that holds what a new record would hold is not written. An unknown
/// field is an error.
/// </remarks>
public static class ContentJson
{
    private static readonly ConcurrentDictionary<ContentVocabulary, JsonSerializerOptions> Cache = new();

    /// <summary>The options for content that uses the given vocabulary.</summary>
    /// <param name="vocabulary">The kinds content may name; the built-in ones when omitted.</param>
    public static JsonSerializerOptions Options(ContentVocabulary? vocabulary = null) =>
        Cache.GetOrAdd(vocabulary ?? ContentVocabulary.BuiltIn, static key => Create(key));

    private static JsonSerializerOptions Create(ContentVocabulary vocabulary)
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type => Shape(type, vocabulary));
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowOutOfOrderMetadataProperties = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            MaxDepth = 64,
            RespectNullableAnnotations = true,
            TypeInfoResolver = resolver,
            Converters =
            {
                new IdConverterFactory(),
                new LocalizationKeyConverter(),
                new OptionalTextKeyConverter(),
                new TintConverter(),
                new FlagsConverterFactory(),
                new EnumConverterFactory(),
            },
        };
        options.MakeReadOnly();
        return options;
    }

    private static void Shape(JsonTypeInfo type, ContentVocabulary vocabulary)
    {
        if (type.Type == typeof(Effect))
        {
            Polymorphic(type, "type", vocabulary.Of<Effect>());
        }
        else if (type.Type == typeof(Condition))
        {
            Polymorphic(type, "type", vocabulary.Of<Condition>());
        }
        else if (type.Type == typeof(EventCommand))
        {
            Polymorphic(type, "do", vocabulary.Of<EventCommand>());
        }
        else if (type.Type == typeof(CutsceneStep))
        {
            Polymorphic(type, "do", vocabulary.Of<CutsceneStep>());
        }

        if (type.Kind == JsonTypeInfoKind.Object)
        {
            OmitDefaults(type);
        }
    }

    private static void Polymorphic(
        JsonTypeInfo type,
        string discriminator,
        IEnumerable<(string Name, Type Type)> derived
    )
    {
        type.PolymorphismOptions = new JsonPolymorphismOptions { TypeDiscriminatorPropertyName = discriminator };
        foreach ((var name, var found) in derived)
        {
            type.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(found, name));
        }
    }

    // Computed properties are not content, and a value a new record already holds says nothing.
    private static void OmitDefaults(JsonTypeInfo type)
    {
        var parameters = type.Type.GetConstructors().MaxBy(found => found.GetParameters().Length)?.GetParameters()
            ?? [];
        for (var i = type.Properties.Count - 1; i >= 0; i--)
        {
            var found = type.Properties[i];
            if (
                found.Set is null
                && !Array.Exists(parameters, parameter =>
                    string.Equals(parameter.Name, found.Name, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                type.Properties.RemoveAt(i);
            }
        }

        // A file reads best with what identifies a definition first.
        foreach (var property in type.Properties)
        {
            property.IsRequired &= type.Type != typeof(DialogueDefinition) || property.Name != "name";
            // Leaving out an optional value or a list says "none"; leaving out anything else is a mistake.
            // The serializer builds a record struct without its constructor, so this is said here for both.
            // A get-only property cannot be marked, the serializer refuses it.
            property.IsRequired |=
                property.Set is not null
                && Array.Exists(parameters, parameter =>
                    !parameter.HasDefaultValue
                    && string.Equals(parameter.Name, property.Name, StringComparison.OrdinalIgnoreCase)
                )
                && !property.IsSetNullable
                && (
                    property.PropertyType == typeof(string)
                    || !typeof(IEnumerable).IsAssignableFrom(property.PropertyType)
                );
            property.Order = property.Name switch
            {
                "id" => -3,
                "name" => -2,
                "description" => -1,
                _ => 0,
            };
        }

        var blank = type.Type.IsAbstract ? null : Blank(type.Type);
        if (blank is null && !type.Type.IsAbstract)
        {
            return;
        }

        foreach (var property in type.Properties)
        {
            if (property.IsRequired || property.Get is not { } get)
            {
                continue;
            }

            var unset =
                blank is not null ? get(blank)
                : property.PropertyType.IsValueType ? Activator.CreateInstance(property.PropertyType)
                : null;
            property.ShouldSerialize = (_, value) =>
                value switch
                {
                    null => false,
                    ICollection list => HasItems(list),
                    _ => !value.Equals(unset),
                };
        }
    }

    // A record as a file that names nothing would make it: its constructor's defaults and its initializers.
    // A record that refuses those has no defaults to leave out.
    private static object? Blank(Type type)
    {
        var constructor = type.GetConstructors().MaxBy(found => found.GetParameters().Length);
        try
        {
            return constructor is null
                ? Activator.CreateInstance(type)
                : constructor.Invoke([
                    .. constructor
                        .GetParameters()
                        .Select(static parameter =>
                            parameter.HasDefaultValue ? parameter.DefaultValue
                            : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType)
                            : null
                        ),
                ]);
        }
        catch (TargetInvocationException)
        {
            return null;
        }
    }

    // A default ImmutableArray is an empty list that throws when asked for its size.
    private static bool HasItems(ICollection list)
    {
        try
        {
            return list.Count > 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private sealed class LocalizationKeyConverter : JsonConverter<LocalizationKey>
    {
        public override LocalizationKey Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => new(reader.GetString() ?? throw new JsonException("A text key cannot be null."));

        public override void Write(Utf8JsonWriter writer, LocalizationKey value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }

    // An empty optional text is no text: "dialogue": "" must not count as having a dialogue.
    private sealed class OptionalTextKeyConverter : JsonConverter<LocalizationKey?>
    {
        public override LocalizationKey? Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => reader.GetString() is { Length: > 0 } text ? new LocalizationKey(text) : null;

        public override void Write(Utf8JsonWriter writer, LocalizationKey? value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value?.Value);
    }

    private sealed class TintConverter : JsonConverter<LookTint>
    {
        public override LookTint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : string.Empty;
            if (
                text is ['#', ..]
                && text.Length is 7 or 9
                && uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packed)
            )
            {
                packed = text.Length == 7 ? (packed << 8) | 0xFF : packed;
                return new LookTint((byte)(packed >> 24), (byte)(packed >> 16), (byte)(packed >> 8), (byte)packed);
            }

            throw new JsonException("A colour is written as \"#RRGGBB\" or \"#RRGGBBAA\".");
        }

        public override void Write(Utf8JsonWriter writer, LookTint value, JsonSerializerOptions options)
        {
            var alpha = value.A == byte.MaxValue ? string.Empty : value.A.ToString("X2", CultureInfo.InvariantCulture);
            writer.WriteStringValue(
                string.Create(CultureInfo.InvariantCulture, $"#{value.R:X2}{value.G:X2}{value.B:X2}{alpha}")
            );
        }
    }

    private sealed class IdConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsValueType
            && typeToConvert.Namespace == typeof(AssetId).Namespace
            && typeToConvert.GetConstructor([typeof(Guid)]) is not null;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(IdConverter<>).MakeGenericType(typeToConvert))!;
    }

    private sealed class IdConverter<T> : JsonConverter<T>
        where T : struct
    {
        private static readonly Func<Guid, T> Make = id => (T)Activator.CreateInstance(typeof(T), id)!;
        private static readonly PropertyInfo Value = typeof(T).GetProperty("Value")!;

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TryGetGuid(out var id) ? Make(id) : throw new JsonException("An id is written as a GUID.");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue((Guid)Value.GetValue(value)!);
    }

    private sealed class EnumConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(EnumConverter<>).MakeGenericType(typeToConvert))!;
    }

    // One name, exactly: the built-in converter also reads "a, b" as a value the enum does not have.
    private sealed class EnumConverter<T> : JsonConverter<T>
        where T : struct, Enum
    {
        private static readonly (string Name, T Value)[] Values =
        [
            .. Enum.GetValues<T>().Select(value => (JsonNamingPolicy.CamelCase.ConvertName(value.ToString()), value)),
        ];

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var name = reader.GetString() ?? string.Empty;
            foreach ((var known, var value) in Values)
            {
                if (known.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return value;
                }
            }

            throw new JsonException(
                $"'{name}' is not a value of {typeof(T).Name}: use one of {string.Join(", ", Values.Select(pair => pair.Name))}."
            );
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            var found = Array.FindIndex(Values, pair => EqualityComparer<T>.Default.Equals(pair.Value, value));
            writer.WriteStringValue(
                found >= 0 ? Values[found].Name : throw new JsonException($"{value} is not a {typeof(T).Name}.")
            );
        }
    }

    private sealed class FlagsConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsEnum && typeToConvert.IsDefined(typeof(FlagsAttribute), inherit: false);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(FlagsConverter<>).MakeGenericType(typeToConvert))!;
    }

    // A list of names; a value that has a name of its own, such as "unisex", may be that one word.
    private sealed class FlagsConverter<T> : JsonConverter<T>
        where T : struct, Enum
    {
        private static readonly (string Name, ulong Bits)[] Named =
        [
            .. Enum.GetValues<T>()
                .Select(value =>
                    (
                        JsonNamingPolicy.CamelCase.ConvertName(value.ToString()),
                        Convert.ToUInt64(value, CultureInfo.InvariantCulture)
                    )
                ),
        ];

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                return (T)Enum.ToObject(typeof(T), BitsOf(reader.GetString()!));
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("Flags are written as a list of names.");
            }

            ulong bits = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                bits |= BitsOf(reader.GetString() ?? string.Empty);
            }

            return (T)Enum.ToObject(typeof(T), bits);
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            var bits = Convert.ToUInt64(value, CultureInfo.InvariantCulture);
            if (ulong.PopCount(bits) > 1 && Array.Find(Named, pair => pair.Bits == bits).Name is { } whole)
            {
                writer.WriteStringValue(whole);
                return;
            }

            writer.WriteStartArray();
            foreach ((var name, var bit) in Named)
            {
                if (ulong.PopCount(bit) == 1 && (bits & bit) != 0)
                {
                    writer.WriteStringValue(name);
                }
            }

            writer.WriteEndArray();
        }

        private static ulong BitsOf(string name)
        {
            var found = Array.FindIndex(Named, pair => pair.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return found >= 0
                ? Named[found].Bits
                : throw new JsonException(
                    $"'{name}' is not a value of {typeof(T).Name}: use {string.Join(", ", Named.Select(pair => pair.Name))}."
                );
        }
    }
}
