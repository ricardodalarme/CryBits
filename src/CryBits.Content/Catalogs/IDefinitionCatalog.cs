using CryBits.Content.Definitions;

namespace CryBits.Content.Catalogs;

/// <summary>
/// A definition catalog of an arbitrary definition type, including types a module adds.
/// </summary>
/// <remarks>
/// The interface exposes only read access to the sorted definitions and their type, so a workspace can
/// carry module definition catalogs without knowing their generic definition type.
/// </remarks>
public interface IDefinitionCatalog
{
    /// <summary>The definition type whose identities the catalog is keyed by.</summary>
    Type DefinitionType { get; }

    /// <summary>The number of definitions in the catalog.</summary>
    int Count { get; }

    /// <summary>The definitions in ascending identity order.</summary>
    IReadOnlyList<object> Definitions { get; }

    /// <summary>Whether a definition has the identity.</summary>
    /// <param name="id">The identity, without its type.</param>
    bool Contains(Guid id);
}
