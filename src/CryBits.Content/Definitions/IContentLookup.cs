using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>Read-only lookup of definitions, map names, and localization for describing content.</summary>
public interface IContentLookup
{
    /// <summary>The localization set for resolving display names.</summary>
    LocalizationSet Localization { get; }

    /// <summary>Returns the definition with <paramref name="id"/>, if present.</summary>
    bool TryGetDefinition<T>(ContentId<T> id, [NotNullWhen(true)] out T? definition)
        where T : Definition<T>;

    /// <summary>Returns the localized name key of the map with <paramref name="id"/>, if present.</summary>
    bool TryGetMapName(MapId id, out LocalizationKey name);
}
