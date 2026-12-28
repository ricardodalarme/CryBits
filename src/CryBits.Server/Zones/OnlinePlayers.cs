using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Server.Zones;

/// <summary>
/// Who is in the world, by name, in every zone. The tick host writes it between ticks, so a zone can find a
/// player of another one.
/// </summary>
public sealed class OnlinePlayers
{
    private readonly Dictionary<string, (EntityKey Player, FixedString64 Name)> _byName =
    [
        with(StringComparer.OrdinalIgnoreCase),
    ];

    internal void Clear() => _byName.Clear();

    internal void Add(EntityKey player, FixedString64 name) =>
        _byName[name.ToString() ?? string.Empty] = (player, name);

    /// <summary>Finds a player by name, however it is capitalised.</summary>
    /// <param name="typed">The name.</param>
    /// <param name="player">The player.</param>
    /// <param name="name">The name as the player has it.</param>
    public bool TryFind(string typed, out EntityKey player, out FixedString64 name)
    {
        var found = _byName.TryGetValue(typed, out var entry);
        (player, name) = entry;
        return found;
    }
}
