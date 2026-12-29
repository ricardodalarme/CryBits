using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using CryBits.Core.Hashing;

namespace CryBits.Content.Catalogs;

/// <summary>
/// Describes the shape of a content model: every type reachable from a root, with its public properties and
/// enum values.
/// </summary>
/// <remarks>
/// The content schema version is derived from this, so a changed type changes the version by itself and two
/// branches that add content never edit the same number. Layout changes of a binary section that leave the
/// types alone are covered by that section's own version.
/// </remarks>
public static class ContentFingerprint
{
    /// <summary>The canonical text of the shape reachable from a root type.</summary>
    /// <param name="root">The type to start from.</param>
    /// <returns>One line per type, in ordinal order.</returns>
    public static string Describe(Type root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var seen = new Dictionary<string, Type>(StringComparer.Ordinal);
        var pending = new Stack<Type>([root]);
        while (pending.TryPop(out var type))
        {
            if (type.IsArray)
            {
                pending.Push(type.GetElementType()!);
                continue;
            }

            foreach (var argument in type.GetGenericArguments())
            {
                pending.Push(argument);
            }

            // Framework types are named by whoever holds them; only our own have a shape to follow.
            if (type.Assembly.GetName().Name?.StartsWith("CryBits.", StringComparison.Ordinal) != true)
            {
                continue;
            }

            var name = Name(type);
            if (seen.TryGetValue(name, out var previous))
            {
                if (previous != type)
                {
                    throw new InvalidOperationException(
                        $"Two distinct types share content fingerprint name '{name}': '{previous.FullName}' and '{type.FullName}'."
                    );
                }

                continue;
            }

            seen[name] = type;

            if (type.IsEnum)
            {
                lines[name] = string.Join(
                    ',',
                    Enum.GetNames(type)
                        .Select(value => $"{value}={Enum.Parse(type, value):D}")
                        .Order(StringComparer.Ordinal)
                );
                continue;
            }

            var members = new List<string>();
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                members.Add($"{property.Name}:{Name(property.PropertyType)}");
                pending.Push(property.PropertyType);
            }

            members.Sort(StringComparer.Ordinal);
            lines[name] = string.Join(',', members);

            // A property typed as a base or an interface can hold any of its subtypes.
            if (!type.IsValueType && !type.IsSealed)
            {
                foreach (
                    var derived in type
                        .Assembly.GetTypes()
                        .Where(other => other != type && type.IsAssignableFrom(other))
                )
                {
                    pending.Push(derived);
                }
            }
        }

        var text = new StringBuilder();
        foreach (var (name, members) in lines)
        {
            text.Append(name).Append('{').Append(members).Append("}\n");
        }

        return text.ToString();
    }

    /// <summary>A positive number that stands for <see cref="Describe"/> of a root type.</summary>
    /// <param name="root">The type to start from.</param>
    /// <returns>The fingerprint, the same on every machine.</returns>
    public static int Of(Type root)
    {
        Span<byte> hash = stackalloc byte[ContentHash.Size];
        ContentHash.FromUtf8(Describe(root)).WriteTo(hash);

        // 30 bits, never zero: a snapshot refuses a version that is not positive.
        return (BinaryPrimitives.ReadInt32LittleEndian(hash) & 0x3FFFFFFF) | 1;
    }

    /// <summary>A name for a type that does not change with its namespace or assembly version.</summary>
    /// <param name="type">The type to name.</param>
    /// <returns>The simple name for CryBits types, or namespace and name for runtime types, plus generic arguments.</returns>
    /// <remarks><see cref="Type.FullName"/> of a generic type carries its arguments' assembly versions.</remarks>
    public static string Name(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        var isOwnType = type.Assembly.GetName().Name?.StartsWith("CryBits.", StringComparison.Ordinal) == true;
        var baseName = isOwnType ? type.Name : type.FullName ?? type.Name;
        if (!type.IsGenericType)
        {
            return baseName;
        }

        var prefix = isOwnType ? type.Name : $"{type.Namespace}.{type.Name}";
        return $"{prefix}<{string.Join(',', type.GetGenericArguments().Select(Name))}>";
    }
}
