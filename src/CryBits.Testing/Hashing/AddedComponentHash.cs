using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Harness.Hashing;

/// <summary>
/// Hashes a component the engine has no writer for, field by field, so padding bytes never count.
/// </summary>
internal static class AddedComponentHash
{
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags AnyField = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Append(ref StateHasher hasher, IComponentColumn column, EntityHandle handle)
    {
        var value = typeof(AddedComponentHash).GetMethod(nameof(Read), AnyStatic)!
            .MakeGenericMethod(column.ComponentType)
            .Invoke(null, [column, handle])!;
        AppendValue(ref hasher, column.ComponentType, value);
    }

    private static object Read<T>(IComponentColumn column, EntityHandle handle)
        where T : unmanaged => ((ComponentColumn<T>)column).Read(handle);

    /// <summary>A nullable hashes a has-value flag, then the value; a boxed empty one is a null reference.</summary>
    private static void AppendValue(ref StateHasher hasher, Type declared, object? value)
    {
        var type = Nullable.GetUnderlyingType(declared);
        if (type is not null)
        {
            hasher.Append(value is null ? (byte)0 : (byte)1);
            if (value is null)
            {
                return;
            }
        }

        type ??= declared;
        ArgumentNullException.ThrowIfNull(value);
        if (type.IsPrimitive || type.IsEnum)
        {
            hasher.Append(value is ulong large ? unchecked((long)large) : Convert.ToInt64(value, CultureInfo.InvariantCulture));
            return;
        }

        if (type.GetCustomAttribute<InlineArrayAttribute>() is { } array)
        {
            var element = type.GetFields(AnyField)[0].FieldType;
            var items = (object?[])typeof(AddedComponentHash).GetMethod(nameof(Elements), AnyStatic)!
                .MakeGenericMethod(type, element)
                .Invoke(null, [value, array.Length])!;
            foreach (var item in items)
            {
                AppendValue(ref hasher, element, item);
            }

            return;
        }

        foreach (var field in type.GetFields(AnyField).OrderBy(f => f.MetadataToken))
        {
            AppendValue(ref hasher, field.FieldType, field.GetValue(value));
        }
    }

    private static object?[] Elements<TArray, TElement>(TArray array, int length)
        where TArray : struct
        where TElement : unmanaged
    {
        var span = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<TArray, TElement>(ref array), length);
        var items = new object?[length];
        for (var i = 0; i < length; i++)
        {
            items[i] = span[i];
        }

        return items;
    }
}
