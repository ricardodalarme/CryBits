using System.Collections;
using System.Collections.Immutable;
using System.Reflection;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// Compares immutable content values by value, including immutable array contents.
/// </summary>
/// <remarks>
/// C# record equality compares <see cref="ImmutableArray{T}"/> members by
/// the identity of their underlying array, so two records with equal list elements are not equal. The
/// editor uses this comparison to decide whether a form edit actually changed the definition before
/// staging a workspace edit.
/// </remarks>
internal static class ContentEquality
{
    /// <summary>Returns whether two content values are structurally equal.</summary>
    public static bool AreEqual(object? left, object? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        if (left.GetType() != right.GetType())
        {
            return false;
        }

        var type = left.GetType();
        if (
            type.IsPrimitive
            || type.IsEnum
            || type == typeof(string)
            || type == typeof(decimal)
            || type == typeof(Guid)
            || type == typeof(DateTime)
            || type == typeof(TimeSpan)
        )
        {
            return Equals(left, right);
        }

        if (left is IEnumerable leftSequence && right is IEnumerable rightSequence)
        {
            var leftEnumerator = Items(leftSequence).GetEnumerator();
            var rightEnumerator = Items(rightSequence).GetEnumerator();
            while (true)
            {
                var leftHas = leftEnumerator.MoveNext();
                var rightHas = rightEnumerator.MoveNext();
                if (leftHas != rightHas)
                {
                    return false;
                }

                if (!leftHas)
                {
                    return true;
                }

                if (!AreEqual(leftEnumerator.Current, rightEnumerator.Current))
                {
                    return false;
                }
            }
        }

        if (type.IsValueType)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!AreEqual(field.GetValue(left), field.GetValue(right)))
                {
                    return false;
                }
            }

            return true;
        }

        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (
                property.CanRead
                && property.GetIndexParameters().Length == 0
                && !AreEqual(property.GetValue(left), property.GetValue(right))
            )
            {
                return false;
            }
        }

        return true;
    }

    // A struct made without its constructor, such as a new list row, holds default arrays that mean "empty".
    private static IEnumerable Items(IEnumerable sequence) =>
        sequence is IStructuralEquatable and IList list
        && sequence.GetType() is { IsGenericType: true } type
        && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>)
        && (bool)type.GetProperty(nameof(ImmutableArray<>.IsDefault))!.GetValue(list)!
            ? Array.Empty<object>()
            : sequence;
}
