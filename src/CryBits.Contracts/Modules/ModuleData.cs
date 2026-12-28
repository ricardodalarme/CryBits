using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CryBits.Core.Time;

namespace CryBits.Contracts.Modules;

/// <summary>
/// How a saved component is written: JSON by field name, so a new field reads as its default in old data.
/// </summary>
/// <remarks>
/// A <see cref="Tick"/> in a component is a moment still to come, such as the end of a cooldown. It is saved as
/// the ticks left and becomes a moment of the loading server's clock, so a restart never leaves it waiting for
/// an old tick number. A fixed list (<c>[InlineArray]</c>) is written without the empty slots at its end.
/// An instance belongs to one thread.
/// </remarks>
public sealed class ModuleData
{
    private readonly TickConverter _ticks = new();
    private readonly JsonSerializerOptions _options;

    /// <summary>Creates a reader and writer.</summary>
    public ModuleData()
    {
        _options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            IncludeFields = true,
            IgnoreReadOnlyProperties = true,
            Converters = { _ticks, new InlineArrayConverter(), new JsonStringEnumConverter() },
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SetIncludedReadOnlyFields } },
        };
    }

    /// <summary>The component as JSON.</summary>
    /// <param name="value">The component.</param>
    /// <param name="now">The tick of the saving server.</param>
    public byte[] Write<T>(in T value, Tick now)
        where T : unmanaged
    {
        _ticks.Now = now.Value;
        _ticks.Counting = false;
        return JsonSerializer.SerializeToUtf8Bytes(value, _options);
    }

    /// <summary>
    /// Whether the last <see cref="Write{T}"/> held a tick still ahead of its <c>now</c>, so that writing the
    /// same value later gives other bytes.
    /// </summary>
    public bool CountingDown => _ticks.Counting;

    /// <summary>Reads a component.</summary>
    /// <returns>False when the bytes are not this component.</returns>
    public bool TryRead<T>(ReadOnlySpan<byte> json, Tick now, out T value)
        where T : unmanaged
    {
        _ticks.Now = now.Value;
        try
        {
            value = JsonSerializer.Deserialize<T>(json, _options);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException)
        {
            value = default;
            return false;
        }
    }

    // A readonly struct keeps its private data in readonly fields; one marked [JsonInclude] is still data.
    private static void SetIncludedReadOnlyFields(JsonTypeInfo type)
    {
        foreach (var property in type.Properties)
        {
            if (
                property.Set is null
                && property.AttributeProvider is FieldInfo { IsInitOnly: true } field
                && field.IsDefined(typeof(JsonIncludeAttribute), inherit: false)
            )
            {
                property.Set = field.SetValue;
            }
        }
    }

    private sealed class TickConverter : JsonConverter<Tick>
    {
        public long Now { get; set; }

        public bool Counting { get; set; }

        public override Tick Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var left = reader.GetInt64();
            return left <= 0 ? Tick.Zero : new Tick(left >= long.MaxValue - Now ? long.MaxValue : Now + left);
        }

        public override void Write(Utf8JsonWriter writer, Tick value, JsonSerializerOptions options)
        {
            Counting |= value.Value > Now;
            writer.WriteNumberValue(Math.Max(0, value.Value - Now));
        }
    }

    private sealed class InlineArrayConverter : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsDefined(typeof(InlineArrayAttribute), inherit: false);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            var element = typeToConvert.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)[
                0
            ];
            return (JsonConverter)
                Activator.CreateInstance(
                    typeof(Converter<,>).MakeGenericType(typeToConvert, element.FieldType),
                    typeToConvert.GetCustomAttribute<InlineArrayAttribute>()!.Length
                )!;
        }

        private sealed class Converter<TList, TElement>(int length) : JsonConverter<TList>
            where TList : unmanaged
            where TElement : unmanaged
        {
            public override TList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                var elements = JsonSerializer.Deserialize<TElement[]>(ref reader, options) ?? [];
                if (elements.Length > length)
                {
                    throw new JsonException($"A list of {elements.Length} does not fit in {length} slots.");
                }

                TList list = default;
                elements.CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.As<TList, TElement>(ref list), length));
                return list;
            }

            public override void Write(Utf8JsonWriter writer, TList value, JsonSerializerOptions options)
            {
                var elements = MemoryMarshal.CreateSpan(ref Unsafe.As<TList, TElement>(ref value), length);
                var used = elements.Length;
                while (used > 0 && !MemoryMarshal.AsBytes(elements.Slice(used - 1, 1)).ContainsAnyExcept((byte)0))
                {
                    used--;
                }

                writer.WriteStartArray();
                foreach (var element in elements[..used])
                {
                    JsonSerializer.Serialize(writer, element, options);
                }

                writer.WriteEndArray();
            }
        }
    }
}
