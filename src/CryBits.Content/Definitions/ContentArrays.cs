using System.Collections.Immutable;

namespace CryBits.Content;

/// <summary>
/// Helpers shared by the immutable content model.
/// </summary>
public static class ContentArrays
{
    /// <summary>Normalizes a possibly-default immutable array to an empty array.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="value">The array to normalize.</param>
    /// <returns>
    /// <paramref name="value"/> when it is initialized; otherwise <see cref="ImmutableArray{T}.Empty"/>.
    /// </returns>
    /// <remarks>
    /// A <c>with { Property = default }</c> expression bypasses property initializers, so every
    /// collection accessor must run this helper to keep the invariant that content collections are
    /// never a default <see cref="ImmutableArray{T}"/>.
    /// </remarks>
    public static ImmutableArray<T> Normalize<T>(ImmutableArray<T> value) =>
        value.IsDefault ? ImmutableArray<T>.Empty : value;
}
