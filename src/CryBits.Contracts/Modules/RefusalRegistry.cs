using System.Collections.Immutable;

namespace CryBits.Contracts.Modules;

/// <summary>One registered refusal reason, its deterministic wire code, localization key and English fallback.</summary>
/// <param name="Name">The lowercase namespaced name (for example <c>rpg.inventory_full</c> or <c>mining.too_hard</c>).</param>
/// <param name="Code">The wire code derived from the name (or the fixed engine refusal value).</param>
/// <param name="TextKey">The localization key shown to the player.</param>
/// <param name="FallbackText">The English fallback text when the localization key is absent.</param>
public sealed record RefusalEntry(string Name, ushort Code, string TextKey, string FallbackText);

/// <summary>The frozen set of refusals declared by a game's modules.</summary>
public sealed class RefusalRegistry
{
    private readonly Dictionary<string, RefusalEntry> _byName;
    private readonly Dictionary<ushort, RefusalEntry> _byCode;

    internal RefusalRegistry(ImmutableArray<RefusalEntry> entries)
    {
        Entries = entries.IsDefault ? [] : entries;
        _byName = [with(StringComparer.Ordinal)];
        _byCode = [];
        foreach (var entry in Entries)
        {
            _byName[entry.Name] = entry;
            _byCode[entry.Code] = entry;
        }
    }

    /// <summary>An empty refusal registry.</summary>
    public static RefusalRegistry Empty { get; } = new([]);

    /// <summary>Every registered refusal, ordered by code.</summary>
    public ImmutableArray<RefusalEntry> Entries { get; }

    /// <summary>Finds a refusal by its registered name.</summary>
    public bool TryGet(string name, out RefusalEntry? entry) => _byName.TryGetValue(name, out entry);

    /// <summary>Finds a refusal by its derived or fixed wire code.</summary>
    public bool TryGet(ushort code, out RefusalEntry? entry) => _byCode.TryGetValue(code, out entry);
}
