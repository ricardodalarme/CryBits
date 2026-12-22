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
        AppendValue(ref hasher, value);
    }

    private static object Read<T>(IComponentColumn column, EntityHandle handle)
        where T : unmanaged => ((ComponentColumn<T>)column).Read(handle);

    private static void AppendValue(ref StateHasher hasher, object value)
    {
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum)
        {
            hasher.Append(value is ulong large ? unchecked((long)large) : Convert.ToInt64(value, CultureInfo.InvariantCulture));
            return;
        }

        if (type.GetCustomAttribute<InlineArrayAttribute>() is { } array)
        {
            var element = type.GetFields(AnyField)[0].FieldType;
            var items = (object[])typeof(AddedComponentHash).GetMethod(nameof(Elements), AnyStatic)!
                .MakeGenericMethod(type, element)
                .Invoke(null, [value, array.Length])!;
            foreach (var item in items)
            {
                AppendValue(ref hasher, item);
            }

            return;
        }

        foreach (var field in type.GetFields(AnyField).OrderBy(f => f.MetadataToken))
        {
            AppendValue(ref hasher, field.GetValue(value)!);
        }
    }

    private static object[] Elements<TArray, TElement>(TArray array, int length)
        where TArray : struct
        where TElement : unmanaged
    {
        var span = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<TArray, TElement>(ref array), length);
        var items = new object[length];
        for (var i = 0; i < length; i++)
        {
            items[i] = span[i];
        }

        return items;
    }
}
