using System.Collections.Immutable;
using System.ComponentModel;
using System.Reflection;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One condition or effect kind a rule row can hold.</summary>
/// <param name="Name">The name content files write.</param>
/// <param name="Type">The record type, or <see langword="null"/> for a kind the editor does not know.</param>
internal sealed record RuleKindChoice(string Name, Type? Type)
{
    /// <summary>The choice shown for a kind the editor does not know; its value is kept as written.</summary>
    public static readonly RuleKindChoice Unknown = new("Unknown (kept as written)", null);

    /// <summary>The words a game maker reads: "give_item" is "Give item".</summary>
    public string Label => Type is null ? Name : char.ToUpperInvariant(Name[0]) + Name[1..].Replace('_', ' ');

    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>One field a condition or effect record can have, read and written through a rule row.</summary>
/// <param name="Path">The dotted property path on the record.</param>
/// <param name="ValueType">The declared property type.</param>
/// <param name="Label">The words a game maker reads.</param>
/// <param name="Help">What the value does.</param>
/// <param name="Form">The record's own form metadata, when it has any.</param>
/// <param name="Owners">The record types that have this field.</param>
internal sealed record RuleField(
    string Path,
    Type ValueType,
    string Label,
    string Help,
    FormAttribute? Form,
    ImmutableHashSet<Type> Owners
)
{
    /// <summary>Whether the field holds the nested conditions of the record.</summary>
    internal bool IsConditions => ValueType == typeof(ImmutableArray<Condition>);
}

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

/// <summary>One editable condition or effect row, backed by the value it came from.</summary>
internal abstract record RuleRow
{
    /// <summary>The kind the row holds.</summary>
    public RuleKindChoice Kind { get; init; } = RuleKindChoice.Unknown;

    /// <summary>The field values shown for the row.</summary>
    public ImmutableDictionary<string, object?> Values
    {
        get;
        init => field = value ?? [];
    } = [];

    /// <summary>
    /// The authored value, so a kind the editor does not know or a field it does not show survives an edit.
    /// </summary>
    public object? Original { get; init; }

    internal object? Get(string path) => Values.TryGetValue(path, out var value) ? value : null;

    internal abstract RuleRow WithValue(string path, object? value);

    internal abstract RuleRow WithKind(RuleKindChoice kind);
}

/// <summary>One editable condition.</summary>
internal sealed record ConditionRow : RuleRow
{
    public static ImmutableArray<ConditionRow> From(
        ImmutableArray<Condition> conditions,
        ContentVocabulary? vocabulary = null
    ) => conditions.IsDefaultOrEmpty ? [] : [.. conditions.Select(condition => From(condition, vocabulary))];

    public static ImmutableArray<Condition> Build(IEnumerable<ConditionRow> rows)
    {
        var built = rows.Select(static row => row.ToCondition()).ToImmutableArray();
        return built.IsEmpty ? [] : built;
    }

    internal static ConditionRow From(Condition condition, ContentVocabulary? vocabulary = null)
    {
        var row = RuleRows.From(condition, vocabulary);
        return new ConditionRow
        {
            Kind = row.Kind,
            Values = row.Values,
            Original = row.Original,
        };
    }

    internal Condition ToCondition() =>
        Kind.Type is { } type ? (Condition)RuleRows.Build(type, Values) : Original as Condition ?? new LevelCondition();

    internal override RuleRow WithValue(string path, object? value) =>
        this with
        {
            Values = Values.SetItem(path, value),
        };

    internal override RuleRow WithKind(RuleKindChoice kind) => this with { Kind = kind };
}

/// <summary>One editable effect.</summary>
internal sealed record EffectRow : RuleRow
{
    public static ImmutableArray<EffectRow> From(
        ImmutableArray<Effect> effects,
        ContentVocabulary? vocabulary = null
    ) => effects.IsDefaultOrEmpty ? [] : [.. effects.Select(effect => From(effect, vocabulary))];

    public static ImmutableArray<Effect> Build(IEnumerable<EffectRow> rows)
    {
        var built = rows.Select(static row => row.ToEffect()).ToImmutableArray();
        return built.IsEmpty ? [] : built;
    }

    internal static EffectRow From(Effect effect, ContentVocabulary? vocabulary = null)
    {
        var row = RuleRows.From(effect, vocabulary);
        return new EffectRow
        {
            Kind = row.Kind,
            Values = row.Values,
            Original = row.Original,
        };
    }

    internal Effect ToEffect() =>
        Kind.Type is { } type
            ? (Effect)RuleRows.Build(type, Values)
            : Original as Effect ?? new ChangeVitalEffect(VitalKind.Hp, 1);

    internal override RuleRow WithValue(string path, object? value) =>
        this with
        {
            Values = Values.SetItem(path, value),
        };

    internal override RuleRow WithKind(RuleKindChoice kind) => this with { Kind = kind };
}

/// <summary>Reads and builds condition and effect records from rule rows.</summary>
internal static class RuleRows
{
    internal static RuleRow From(Effect record, ContentVocabulary? vocabulary = null) => FromCore(record, vocabulary);

    internal static RuleRow From(Condition record, ContentVocabulary? vocabulary = null) =>
        FromCore(record, vocabulary);

    private static RuleRowPlaceholder FromCore(object record, ContentVocabulary? vocabulary)
    {
        var type = record.GetType();
        var known = (vocabulary ?? ContentVocabulary.BuiltIn).TryGetName(type, out var registered);
        if (!known)
        {
            var keep = new RuleRowPlaceholder { Kind = RuleKindChoice.Unknown, Original = record };
            return keep;
        }

        var values = ReadValues(record, vocabulary);
        return new RuleRowPlaceholder { Kind = new RuleKindChoice(registered!, type), Values = values };
    }

    private static ImmutableDictionary<string, object?> ReadValues(object record, ContentVocabulary? vocabulary)
    {
        var builder = ImmutableDictionary.CreateBuilder<string, object?>(StringComparer.Ordinal);
        foreach (var field in RuleFields.Describe(record.GetType()))
        {
            var value = RecordAccess.GetPath(record, field.Path);
            if (field.IsConditions && value is ImmutableArray<Condition> conditions)
            {
                builder[field.Path] = ConditionRow.From(conditions, vocabulary);
            }
            else if (field.IsConditions)
            {
                builder[field.Path] = ImmutableArray<ConditionRow>.Empty;
            }
            else
            {
                builder[field.Path] = value;
            }
        }

        return builder.ToImmutable();
    }

    internal static object Build(Type type, ImmutableDictionary<string, object?> values)
    {
        var instance = Create(type, values);
        foreach (var field in RuleFields.Describe(type))
        {
            if (!values.TryGetValue(field.Path, out var raw))
            {
                continue;
            }

            object? converted;
            if (field.IsConditions)
            {
                converted =
                    raw is IEnumerable<ConditionRow> rows ? ConditionRow.Build(rows)
                    : raw is ImmutableArray<Condition> conditions ? conditions
                    : [];
            }
            else if (raw is null)
            {
                if (!field.ValueType.IsValueType || Nullable.GetUnderlyingType(field.ValueType) is not null)
                {
                    converted = null;
                }
                else
                {
                    continue;
                }
            }
            else if (raw is string { Length: 0 } && IsNullableString(type, field.Path))
            {
                converted = null;
            }
            else
            {
                converted = raw;
            }

            try
            {
                instance = field.Path.Contains('.', StringComparison.Ordinal)
                    ? RecordAccess.SetPath(instance, field.Path, converted)
                    : RecordAccess.SetMember(instance, field.Path, converted);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                // A value from another kind that this record does not take keeps its default.
            }
        }

        return instance;
    }

    private static object Create(Type type, ImmutableDictionary<string, object?> values)
    {
        var constructor = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public)
            .OrderBy(static candidate => candidate.GetParameters().Length)
            .FirstOrDefault()
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"The record '{type.Name}' has no public constructor.")
            );
        var arguments = constructor
            .GetParameters()
            .Select(parameter =>
            {
                var key = values.Keys.FirstOrDefault(candidate =>
                    string.Equals(candidate, parameter.Name, StringComparison.OrdinalIgnoreCase)
                );
                if (key is not null && values.TryGetValue(key, out var raw) && raw is not null)
                {
                    if (parameter.ParameterType == typeof(ImmutableArray<Condition>))
                    {
                        return raw is IEnumerable<ConditionRow> rows ? ConditionRow.Build(rows) : [];
                    }

                    try
                    {
                        return RecordAccess.Coerce(raw, parameter.ParameterType);
                    }
                    catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidCastException)
                    {
                        // A different record may reuse a field name with an incompatible type.
                    }
                }

                if (parameter.HasDefaultValue)
                {
                    return parameter.DefaultValue;
                }

                var parameterType = parameter.ParameterType;
                return parameterType == typeof(string) ? string.Empty
                    : parameterType.IsValueType ? Activator.CreateInstance(parameterType)
                    : null;
            })
            .ToArray();
        return constructor.Invoke(arguments);
    }

    private static bool IsNullableString(Type root, string path)
    {
        var current = root;
        PropertyInfo? property = null;
        foreach (var part in path.Split('.'))
        {
            property = current.GetProperty(part, BindingFlags.Instance | BindingFlags.Public);
            if (property is null)
            {
                return false;
            }

            current = property.PropertyType;
        }

        return property is not null
            && property.PropertyType == typeof(string)
            && new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable;
    }

    private sealed record RuleRowPlaceholder : RuleRow
    {
        internal override RuleRow WithValue(string path, object? value) => this;

        internal override RuleRow WithKind(RuleKindChoice kind) => this with { Kind = kind };
    }
}
