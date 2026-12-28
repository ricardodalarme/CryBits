using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Catalogs;

/// <summary>
/// The guard of the one walk: a value of every reference, asset and text key field of every definition type
/// must be found. It fills the records field by field, so a new type or field is covered without a change here.
/// </summary>
public sealed class ContentWalkTests
{
    public static TheoryData<Type> Roots =>
        [.. ContentType.BuiltIn.Select(static type => type.RecordType).Append(typeof(MapDefinition))];

    [Theory]
    [MemberData(nameof(Roots))]
    public void Every_reference_asset_and_text_key_is_found(Type rootType)
    {
        var planted = new Dictionary<object, string>();
        var root = Build(rootType, rootType.Name, planted, []);

        var found = new HashSet<object>();
        ContentWalk.Visit(root!, site =>
        {
            found.Add(site.Value);
            return true;
        });

        // The root's own identity is not a reference.
        var own = rootType.GetProperty("Id")?.GetValue(root);
        var missed = planted
            .Where(pair => !found.Contains(pair.Key) && !pair.Key.Equals(own))
            .Select(static pair => pair.Value);
        Assert.Empty(missed);
    }

    private static object? Build(Type type, string where, Dictionary<object, string> planted, HashSet<Type> open)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(AssetId))
        {
            return Plant(new AssetId(Guid.NewGuid()), where, planted);
        }

        if (type == typeof(MapId))
        {
            return Plant(new MapId(Guid.NewGuid()), where, planted);
        }

        if (type == typeof(LocalizationKey))
        {
            return Plant(new LocalizationKey("key." + Guid.NewGuid().ToString("N")), where, planted);
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ContentId<>))
        {
            return Plant(Activator.CreateInstance(type, Guid.NewGuid())!, where, planted);
        }

        if (type == typeof(string))
        {
            return "text";
        }

        if (
            type.IsPrimitive
            || type.IsEnum
            || type.Namespace?.StartsWith("CryBits", StringComparison.Ordinal) != true
                && !type.IsGenericType
                && !type.IsArray
        )
        {
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            var element = type.GetGenericArguments()[0];
            var items = Concrete(element)
                .Where(candidate => !open.Contains(candidate))
                .Select(candidate => Build(candidate, where + "[]", planted, open))
                .ToArray();
            var array = Array.CreateInstance(element, items.Length);
            items.CopyTo(array, 0);
            return typeof(ImmutableCollectionsMarshal)
                .GetMethod(nameof(ImmutableCollectionsMarshal.AsImmutableArray))!
                .MakeGenericMethod(element)
                .Invoke(null, [array]);
        }

        // Arrays are caches behind the properties, such as the chunk index of a map.
        if (type.IsArray)
        {
            return Array.CreateInstance(type.GetElementType()!, 0);
        }

        if (type.IsAbstract)
        {
            var first = Concrete(type).FirstOrDefault(candidate => !open.Contains(candidate));
            return first is null ? null : Build(first, where, planted, open);
        }

        if (type.Namespace?.StartsWith("CryBits", StringComparison.Ordinal) != true || !open.Add(type))
        {
            return null;
        }

        var value = RuntimeHelpers.GetUninitializedObject(type);
        for (
            var current = type;
            current is not null && current != typeof(object) && current != typeof(ValueType);
            current = current.BaseType
        )
        {
            foreach (
                var field in current.GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly
                )
            )
            {
                field.SetValue(value, Build(field.FieldType, $"{where}.{field.Name}", planted, open));
            }
        }

        open.Remove(type);
        return value;
    }

    // An abstract type stands for every record that derives from it, such as each event command.
    private static IEnumerable<Type> Concrete(Type type) =>
        type.IsAbstract
            ? type.Assembly.GetTypes().Where(candidate => !candidate.IsAbstract && candidate.IsAssignableTo(type))
            : [type];

    private static object Plant(object value, string where, Dictionary<object, string> planted)
    {
        planted[value] = where;
        return value;
    }
}
