using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace CryBits.Contracts.Modules;

/// <summary>The layout of a type as two programs must agree on it: every field name and type, all the way down.</summary>
internal static class TypeShape
{
    /// <summary>Appends the shape and returns the path of the first field that is not an exact value, or null.</summary>
    public static string? Describe(Type type, StringBuilder text)
    {
        string? inexact = null;
        Walk(type, type.Name, text, [], ref inexact);
        return inexact;
    }

    private static void Walk(Type type, string path, StringBuilder text, HashSet<Type> open, ref string? inexact)
    {
        if (
            type == typeof(float)
            || type == typeof(double)
            || type == typeof(Half)
            || type == typeof(nint)
            || type == typeof(nuint)
            || type.IsPointer
        )
        {
            inexact ??= $"{path} ({type.Name})";
        }

        if (type.IsArray)
        {
            Walk(type.GetElementType()!, path + "[]", text, open, ref inexact);
            text.Append("[]");
            return;
        }

        if (IsRuntime(type))
        {
            text.Append(type.Namespace).Append('.').Append(type.Name);
        }
        else
        {
            text.Append(type.Name);
        }
        if (type.IsEnum)
        {
            var number = Enum.GetUnderlyingType(type);
            text.Append(':').Append(number.Name).Append('(');
            foreach (var name in Enum.GetNames(type))
            {
                var value = Convert.ChangeType(Enum.Parse(type, name), number, CultureInfo.InvariantCulture);
                text.Append(name).Append('=').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append(',');
            }

            text.Append(')');
            return;
        }

        // Anything else of the runtime may hide a float (vectors, Complex) or a machine's own clock.
        if (type.IsValueType && IsRuntime(type) && !Recognised(type))
        {
            inexact ??= $"{path} ({type.Name})";
        }

        // What a generic type holds is part of the contract: a list entry, or the target of a content id.
        if (type.IsGenericType)
        {
            text.Append('<');
            foreach (var argument in type.GetGenericArguments())
            {
                if (type.Name.StartsWith("ContentId`", StringComparison.Ordinal))
                {
                    text.Append(argument.Name);
                }
                else
                {
                    Walk(argument, path + "[]", text, open, ref inexact);
                }

                text.Append(',');
            }

            text.Append('>');
        }

        // Types of the runtime are named, not opened: their private fields are not part of a game's contract.
        if (IsRuntime(type) || !open.Add(type))
        {
            return;
        }

        if (type.GetCustomAttribute<InlineArrayAttribute>() is { } array)
        {
            text.Append('*').Append(array.Length);
        }

        text.Append('{');
        foreach (var field in Fields(type))
        {
            var name = field.Name.StartsWith('<', StringComparison.Ordinal)
                ? field.Name[1..field.Name.IndexOf('>', StringComparison.Ordinal)]
                : field.Name;
            text.Append(name).Append(':');
            Walk(field.FieldType, $"{path}.{name}", text, open, ref inexact);
            text.Append(';');
        }

        text.Append('}');
        open.Remove(type);
    }

    private static bool IsRuntime(Type type) =>
        type.Namespace is { } space && (space == "System" || space.StartsWith("System.", StringComparison.Ordinal));

    /// <summary>The runtime's value types that are exact numbers, ids, or only hold other checked types.</summary>
    private static bool Recognised(Type type) =>
        type.IsPrimitive
        || type == typeof(Guid)
        || (
            type.IsGenericType
            && (
                Nullable.GetUnderlyingType(type) is not null
                || type.GetGenericTypeDefinition() == typeof(ImmutableArray<>)
                || type.Name.StartsWith("ValueTuple`", StringComparison.Ordinal)
            )
        );

    /// <summary>The instance fields of a type and its base types, base first, each in declaration order.</summary>
    private static IEnumerable<FieldInfo> Fields(Type type)
    {
        var inherited =
            type.BaseType is { } parent && parent != typeof(object) && parent != typeof(ValueType)
                ? Fields(parent)
                : [];
        return inherited.Concat(
            type.GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly
                )
                .OrderBy(f => f.MetadataToken)
        );
    }
}
