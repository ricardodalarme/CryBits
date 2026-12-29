using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// Reads and replaces members of immutable content records without mutating them in place.
/// </summary>
/// <remarks>
/// A definition is a record graph of init-only properties, positional record structs and immutable
/// arrays. Reflection cannot express a C# <c>with</c> expression, so replacing a value shallow-clones the
/// record, assigns the member on the clone, or reconstructs a positional value through its constructor.
/// The original instance is never changed.
/// </remarks>
internal static class RecordAccess
{
    private const BindingFlags InstancePublic = BindingFlags.Instance | BindingFlags.Public;
    private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly MethodInfo MemberwiseCloneMethod = typeof(object).GetMethod(
        "MemberwiseClone",
        InstanceAny
    )!;

    // The end of a version 7 id is random; its start is the time, the same for a minute.
    private static string NewKey(string kind, Guid id) =>
        FormattableString.Invariant($"{kind}_{id.ToString("N")[^8..]}");

    /// <summary>Creates a default definition value that carries the supplied identity.</summary>
    public static object CreateDefaultDefinition(Type definitionType, Guid id)
    {
        var definition = Activator.CreateInstance(definitionType)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"Cannot create a default '{definitionType.Name}'.")
            );
        definition = definition switch
        {
            ItemDefinition item => item with { MaxStack = 1 },
            NpcDefinition npc => npc with { MovementSpeed = 1, Vitals = new Vitals(1, 0, 1, 0) },
            ClassDefinition hero => hero with
            {
                AllowedGenders = Gender.Unisex,
                StartDirection = Core.Math.Direction.Down,
                BaseVitals = new Vitals(1, 0, 1, 0),
            },
            VariableDefinition variable => variable with { Kind = VariableType.Switch },
            StatusDefinition status => status with
            {
                Polarity = StatusPolarity.Negative,
                DurationTicks = 100,
                MaxStacks = 1,
                EndTriggers = StatusEndTrigger.Death,
            },
            _ => definition,
        };
        var idType = typeof(ContentId<>).MakeGenericType(definitionType);
        var contentId = Activator.CreateInstance(idType, id)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"Cannot create a content identity for '{definitionType.Name}'.")
            );
        SetDirect(definition, "Id", contentId);
        if (
            definitionType.GetProperty("Name", InstancePublic) is { } name
            && name.PropertyType == typeof(LocalizationKey)
        )
        {
            SetDirect(definition, "Name", LocalizationKey.Empty);
        }

        // A key is refused when the file is read back, so a new entry starts with one.
        if (definitionType.GetProperty("Key", InstancePublic)?.PropertyType == typeof(string))
        {
            var kind = definitionType
                .Name.Replace("Definition", string.Empty, StringComparison.Ordinal)
                .ToLowerInvariant();
            SetDirect(definition, "Key", NewKey(kind, id));
        }

        // Class records carry required string members (for example a dialogue node key). Give them an
        // empty string so a reading form can never observe null.
        foreach (var property in definitionType.GetProperties(InstancePublic))
        {
            if (
                property.PropertyType == typeof(string)
                && property.CanRead
                && property.SetMethod is not null
                && property.GetValue(definition) is null
            )
            {
                SetDirect(definition, property.Name, string.Empty);
            }
        }

        return definition;
    }

    /// <summary>Creates a default row value for a list element type.</summary>
    public static object CreateDefaultRow(Type rowType)
    {
        var row = Activator.CreateInstance(rowType)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"Cannot create a default '{rowType.Name}'.")
            );
        foreach (var property in rowType.GetProperties(InstancePublic))
        {
            if (
                property.PropertyType == typeof(string)
                && property.CanRead
                && property.SetMethod is not null
                && property.GetValue(row) is null
            )
            {
                row = WithProperty(row, property, string.Empty);
            }
            else if (
                property.PropertyType == typeof(LocalizationKey)
                && property.SetMethod is not null
                && property.GetValue(row) is LocalizationKey key
                && key.IsEmpty
            )
            {
                row = WithProperty(row, property, LocalizationKey.Empty);
            }
        }

        return row;
    }

    /// <summary>Reads a dotted property path from a record.</summary>
    public static object? GetPath(object record, string path)
    {
        var current = record;
        foreach (var segment in path.Split('.'))
        {
            var property = FindProperty(current.GetType(), segment)
                ?? throw new InvalidOperationException(
                    FormattableString.Invariant($"'{current.GetType().Name}' has no property '{segment}'.")
                );
            current = property.GetValue(current);
            if (current is null)
            {
                return null;
            }
        }

        return current;
    }

    /// <summary>Replaces a dotted property path and returns the replacement record.</summary>
    public static object SetPath(object record, string path, object? value)
    {
        var segments = path.Split('.');
        return SetPath(record, segments, 0, value);
    }

    /// <summary>Reads a named property from a list row.</summary>
    public static object? GetMember(object row, string name)
    {
        var property = FindProperty(row.GetType(), name)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"'{row.GetType().Name}' has no property '{name}'.")
            );
        return property.GetValue(row);
    }

    /// <summary>Replaces a named property on a list row.</summary>
    public static object SetMember(object row, string name, object? value)
    {
        var property = FindProperty(row.GetType(), name)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"'{row.GetType().Name}' has no property '{name}'.")
            );
        return WithProperty(row, property, value);
    }

    /// <summary>Boxes every element of an immutable array property for a list editor.</summary>
    public static IReadOnlyList<object> ReadList(object? value)
    {
        if (value is null)
        {
            return [];
        }

        if (value is string)
        {
            return [value];
        }

        if (value is IEnumerable enumerable)
        {
            var rows = new List<object>();
            foreach (var item in enumerable)
            {
                if (item is not null)
                {
                    rows.Add(item);
                }
            }

            return rows;
        }

        return [];
    }

    /// <summary>Builds an immutable array of the element type from edited rows.</summary>
    public static object CreateImmutableArray(Type elementType, IReadOnlyList<object> rows)
    {
        var method = typeof(RecordAccess)
            .GetMethod(nameof(CreateImmutableArrayCore), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(elementType);
        return method.Invoke(null, [rows])!;
    }

    public static object? Coerce(object? value, Type targetType)
    {
        if (value is null)
        {
            return targetType.IsValueType && Nullable.GetUnderlyingType(targetType) is null
                ? Activator.CreateInstance(targetType)
                : null;
        }

        var nullable = Nullable.GetUnderlyingType(targetType);
        if (nullable is not null)
        {
            return Coerce(value, nullable);
        }

        if (targetType.IsInstanceOfType(value))
        {
            return value;
        }

        if (targetType.IsEnum)
        {
            return value is string name
                ? Enum.Parse(targetType, name, ignoreCase: false)
                : Enum.ToObject(targetType, value);
        }

        if (targetType == typeof(string))
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(int))
        {
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(long))
        {
            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(bool))
        {
            return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
        }

        var guidConstructor = targetType.GetConstructor([typeof(Guid)]);
        if (guidConstructor is not null && value is string text && Guid.TryParse(text, out var id))
        {
            return guidConstructor.Invoke([id]);
        }

        if (targetType.IsAssignableFrom(typeof(LocalizationKey)) && value is string keyText)
        {
            return new LocalizationKey(keyText);
        }

        return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
    }

    private static object SetPath(object record, string[] segments, int index, object? value)
    {
        var property = FindProperty(record.GetType(), segments[index])
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"'{record.GetType().Name}' has no property '{segments[index]}'.")
            );
        var memberValue = value;
        if (index < segments.Length - 1)
        {
            var child = property.GetValue(record)
                ?? throw new InvalidOperationException(
                    FormattableString.Invariant(
                        $"'{record.GetType().Name}.{segments[index]}' is null on the way to '{string.Join('.', segments)}'."
                    )
                );
            memberValue = SetPath(child, segments, index + 1, value);
        }

        return WithProperty(record, property, memberValue);
    }

    private static object WithProperty(object record, PropertyInfo property, object? value)
    {
        var coerced = Coerce(value, property.PropertyType);
        if (property.SetMethod is not null)
        {
            var clone = MemberwiseCloneMethod.Invoke(record, null)!;
            property.SetValue(clone, coerced);
            return clone;
        }

        return Reconstruct(record, property.Name, coerced);
    }

    private static object Reconstruct(object record, string changedName, object? changedValue)
    {
        var type = record.GetType();
        var properties = type.GetProperties(InstancePublic)
            .Where(static property => property.CanRead && property.GetIndexParameters().Length == 0)
            .ToArray();
        var constructor = type.GetConstructors(InstancePublic)
            .Where(candidate => candidate.GetParameters().Length == properties.Length)
            .FirstOrDefault(candidate =>
                candidate
                    .GetParameters()
                    .All(parameter =>
                        properties.Any(property =>
                            string.Equals(property.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)
                        )
                    )
            )
            ?? throw new InvalidOperationException(
                FormattableString.Invariant(
                    $"'{type.Name}' has no settable '{changedName}' and no matching constructor to rebuild it."
                )
            );
        var arguments = constructor
            .GetParameters()
            .Select(parameter =>
            {
                var property = properties.First(candidate =>
                    string.Equals(candidate.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)
                );
                return string.Equals(property.Name, changedName, StringComparison.Ordinal)
                    ? Coerce(changedValue, parameter.ParameterType)
                    : property.GetValue(record);
            })
            .ToArray();
        return constructor.Invoke(arguments);
    }

    private static PropertyInfo? FindProperty(Type type, string name) =>
        type.GetProperty(name, InstancePublic | BindingFlags.IgnoreCase) ?? type.GetProperty(name, InstancePublic);

    private static void SetDirect(object record, string name, object? value)
    {
        var property = FindProperty(record.GetType(), name)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"'{record.GetType().Name}' has no property '{name}'.")
            );
        property.SetValue(record, Coerce(value, property.PropertyType));
    }

    private static ImmutableArray<T> CreateImmutableArrayCore<T>(IReadOnlyList<object> rows) =>
        [.. rows.Select(static row => (T)row)];
}
