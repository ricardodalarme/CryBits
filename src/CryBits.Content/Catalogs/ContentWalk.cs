using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Content.Catalogs;

/// <summary>One value found inside a definition or map.</summary>
/// <param name="Field">Where it is, in the casing of the JSON file, such as <c>drops[0].item</c>.</param>
/// <param name="Value">The value.</param>
/// <param name="Required">Whether the field is a required member of its record.</param>
public readonly record struct ContentSite(string Field, object Value, bool Required);

/// <summary>
/// The one walk over the values of a definition or map. Validation, find-uses, asset usage and translation
/// checks all use it, so a new type or field needs no list of its own to be found.
/// </summary>
/// <remarks>
/// References are <see cref="ContentId{T}"/>, <see cref="AssetId"/> and <see cref="MapId"/> values and texts
/// are <see cref="LocalizationKey"/> values. The identity of the root itself is not a reference.
/// </remarks>
public static class ContentWalk
{
    private const int MaxDepth = 32;

    /// <summary>Visits every value inside the root.</summary>
    /// <param name="root">A definition or a map definition.</param>
    /// <param name="visit">Called for each value; returns whether to look inside it too.</param>
    public static void Visit(object root, Func<ContentSite, bool> visit)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(visit);
        Members(root, string.Empty, 0, visit);
    }

    /// <summary>The values of one type inside the root, in field order.</summary>
    /// <typeparam name="T">The type looked for, such as <see cref="AssetId"/>.</typeparam>
    /// <param name="root">A definition or a map definition.</param>
    public static IReadOnlyList<(string Field, T Value, bool Required)> Find<T>(object root)
    {
        var found = new List<(string, T, bool)>();
        Visit(root, site =>
        {
            if (site.Value is not T value)
            {
                return true;
            }

            found.Add((site.Field, value, site.Required));
            return false;
        });
        return found;
    }

    /// <summary>Reads a value as a reference to a definition.</summary>
    /// <param name="value">A value of the walk.</param>
    /// <param name="target">The definition type it names.</param>
    /// <param name="id">The identity it names.</param>
    public static bool IsDefinitionReference(object value, out Type target, out Guid id)
    {
        ArgumentNullException.ThrowIfNull(value);
        var type = value.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ContentId<>))
        {
            target = type.GetGenericArguments()[0];
            id = (Guid)type.GetProperty("Value")!.GetValue(value)!;
            return true;
        }

        target = typeof(void);
        id = Guid.Empty;
        return false;
    }

    private static void Value(object? value, string field, bool required, int depth, Func<ContentSite, bool> visit)
    {
        if (value is null || depth > MaxDepth || !visit(new ContentSite(field, value, required)))
        {
            return;
        }

        var type = value.GetType();
        if (
            value is string or LocalizationKey or AssetId or MapId
            || type.IsPrimitive
            || type.IsEnum
            || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ContentId<>))
        )
        {
            return;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
        {
            Value(type.GetProperty("Key")!.GetValue(value), $"{field} (key)", required, depth + 1, visit);
            Value(type.GetProperty("Value")!.GetValue(value), field, required, depth + 1, visit);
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
                Value(item, $"{field}[{index++}]", required, depth + 1, visit);
            }

            return;
        }

        // Core values, such as positions and bounds, hold no reference, and their computed sizes can overflow.
        if (
            type.Namespace?.StartsWith("System", StringComparison.Ordinal) != true
            && type.Namespace?.StartsWith("CryBits.Core", StringComparison.Ordinal) != true
        )
        {
            Members(value, field, depth, visit);
        }
    }

    private static void Members(object value, string path, int depth, Func<ContentSite, bool> visit)
    {
        foreach (var property in value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (
                property.GetIndexParameters().Length > 0
                || property.PropertyType.IsByRefLike
                || (depth == 0 && property.Name == "Id")
            )
            {
                continue;
            }

            var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            Value(
                property.GetValue(value),
                path.Length == 0 ? name : $"{path}.{name}",
                property.IsDefined(typeof(RequiredMemberAttribute), inherit: true),
                depth + 1,
                visit
            );
        }
    }
}
