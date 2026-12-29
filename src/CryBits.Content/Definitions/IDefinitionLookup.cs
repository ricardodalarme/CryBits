using System.Diagnostics.CodeAnalysis;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>Looks up immutable definitions by identity.</summary>
/// <typeparam name="T">The definition type.</typeparam>
public interface IDefinitionLookup<T>
    where T : Definition<T>
{
    /// <summary>Returns the definition with <paramref name="id"/>, if present.</summary>
    bool TryGet(ContentId<T> id, [NotNullWhen(true)] out T? definition);
}
