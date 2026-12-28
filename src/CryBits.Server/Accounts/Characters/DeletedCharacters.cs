using System.Collections.Concurrent;
using CryBits.Core.Ids;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// The characters deleted since the last tick. Deleting happens on a connection, and what the world keeps
/// about a character belongs to the tick thread, so this carries the identity across.
/// </summary>
public sealed class DeletedCharacters
{
    private const int Capacity = 1024;

    private readonly ConcurrentQueue<EntityKey> _keys = new();

    /// <summary>Reports a character that no longer exists.</summary>
    /// <param name="characterId">The stored character identity.</param>
    /// <returns><see langword="false"/> when the queue is full and the report is dropped.</returns>
    public bool Add(Guid characterId)
    {
        if (_keys.Count >= Capacity)
        {
            return false;
        }

        _keys.Enqueue(new EntityKey(characterId));
        return true;
    }

    /// <summary>Takes the next reported character.</summary>
    /// <param name="character">The character.</param>
    public bool TryTake(out EntityKey character) => _keys.TryDequeue(out character);
}
