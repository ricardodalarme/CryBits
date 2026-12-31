using System.Collections.Immutable;
using System.Reflection;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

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
