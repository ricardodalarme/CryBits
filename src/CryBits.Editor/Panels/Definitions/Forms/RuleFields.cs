using System.Collections.Immutable;
using System.ComponentModel;
using System.Reflection;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>The fields of one condition or effect record type, and how to read and write them.</summary>
internal static class RuleFields
{
    internal static ImmutableArray<RuleField> Describe(Type root)
    {
        var fields = ImmutableArray.CreateBuilder<RuleField>();
        Flatten(root, string.Empty, null, fields);
        return fields.ToImmutable();
    }

    internal static ImmutableArray<RuleField> DescribeMany(IEnumerable<Type> roots)
    {
        var byPath = new Dictionary<string, (RuleField Field, HashSet<Type> Owners)>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            foreach (var field in Describe(root))
            {
                if (!byPath.TryGetValue(field.Path, out var existing))
                {
                    byPath[field.Path] = (field with { Owners = [] }, [root]);
                }
                else
                {
                    existing.Owners.Add(root);
                    var type = Broaden(existing.Field.ValueType, field.ValueType);
                    byPath[field.Path] = (
                        existing.Field with
                        {
                            ValueType = type,
                            Owners = [.. existing.Owners],
                        },
                        existing.Owners
                    );
                }
            }
        }

        return [.. byPath.Values.Select(static entry => entry.Field with { Owners = [.. entry.Owners] })];
    }

    private static Type Broaden(Type left, Type right)
    {
        if (left == right)
        {
            return left;
        }

        var leftUnderlying = Nullable.GetUnderlyingType(left) ?? left;
        var rightUnderlying = Nullable.GetUnderlyingType(right) ?? right;
        var nullable = Nullable.GetUnderlyingType(left) is not null || Nullable.GetUnderlyingType(right) is not null;
        Type chosen;
        if (leftUnderlying == rightUnderlying)
        {
            chosen = leftUnderlying;
        }
        else if (leftUnderlying == typeof(int) && rightUnderlying == typeof(long))
        {
            chosen = typeof(long);
        }
        else if (rightUnderlying == typeof(int) && leftUnderlying == typeof(long))
        {
            chosen = typeof(long);
        }
        else
        {
            chosen = leftUnderlying;
        }

        return nullable && chosen.IsValueType ? typeof(Nullable<>).MakeGenericType(chosen) : chosen;
    }

    internal static void Flatten(
        Type type,
        string prefix,
        string? parentLabel,
        ImmutableArray<RuleField>.Builder fields
    )
    {
        foreach (var property in Editable(type))
        {
            var form = property.GetCustomAttribute<FormAttribute>();
            if (form?.Hidden == true || property.Name == "Type")
            {
                continue;
            }

            var path = prefix.Length == 0 ? property.Name : $"{prefix}.{property.Name}";
            var label = form is { Label.Length: > 0 }
                ? form.Label
                : property.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName
                    ?? (
                        parentLabel is null
                            ? DefinitionFormSchema.Humanize(property.Name)
                            : $"{parentLabel} {DefinitionFormSchema.Humanize(property.Name)}"
                    );
            var help = form is { Help.Length: > 0 }
                ? form.Help
                : property.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty;
            var declared = property.PropertyType;
            var effective = Nullable.GetUnderlyingType(declared) ?? declared;
            if (effective.IsValueType && IsNested(effective))
            {
                Flatten(effective, path, label, fields);
                continue;
            }

            fields.Add(new RuleField(path, declared, label, help, form, [type]));
        }
    }

    internal static bool IsNested(Type type) =>
        !type.IsEnum
        && type != typeof(ContentId<>)
        && !type.IsGenericType
        && type != typeof(AssetId)
        && type != typeof(MapId)
        && type != typeof(LocalizationKey)
        && type != typeof(LookTint)
        && !type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true
        && Editable(type).Any();

    internal static IEnumerable<PropertyInfo> Editable(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(static property =>
                property.GetIndexParameters().Length == 0 && property.SetMethod is { IsPublic: true }
            )
            .OrderBy(static property => Depth(property.DeclaringType!))
            .ThenBy(static property => property.MetadataToken);

    private static int Depth(Type type) => type.BaseType is { } parent ? Depth(parent) + 1 : 0;
}
