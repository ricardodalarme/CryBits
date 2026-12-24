using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Screens.Shared;

/// <summary>The other players around, and the names remembered for those met before.</summary>
public sealed class PlayerNames(ScreenContext context)
{
    private const string Unknown = "Someone";
    private readonly Dictionary<EntityKey, string> _known = [];

    /// <summary>The one of this window list.</summary>
    public static PlayerNames Of(ScreenContext context) => context.Shared(static c => new PlayerNames(c));

    /// <summary>The name of a player, remembered after they leave view.</summary>
    /// <param name="key">Who.</param>
    public string Name(EntityKey key)
    {
        if (key == context.Player.Key && context.Player.Name.Length > 0)
        {
            return context.Player.Name;
        }

        if (_known.TryGetValue(key, out string? known))
        {
            return known;
        }

        if (context.World.TryGet(key, out ReplicaEntity? entity)
            && entity.Profile is { } profile
            && profile.Name.Length > 0)
        {
            _known[key] = profile.Name;
            return profile.Name;
        }

        return Unknown;
    }

    /// <summary>Keeps the name of a player in view.</summary>
    /// <param name="key">Who.</param>
    public void Remember(EntityKey key)
    {
        string name = Name(key);
        if (name != Unknown && !key.IsEmpty)
        {
            _known[key] = name;
        }
    }

    /// <summary>Keeps a name the server told.</summary>
    /// <param name="key">Who.</param>
    /// <param name="name">What they are called.</param>
    public void Learn(EntityKey key, string name)
    {
        if (!string.IsNullOrEmpty(name))
        {
            _known[key] = name;
        }
    }

    /// <summary>Whether a player is in the replica.</summary>
    /// <param name="key">Who.</param>
    public bool IsNearby(EntityKey key) =>
        !key.IsEmpty
        && context.World.TryGet(key, out ReplicaEntity? entity)
        && entity.Kind == EntityKind.Player;

    /// <summary>The other players in the replica, in a stable order.</summary>
    public List<EntityKey> Nearby()
    {
        var players = new List<EntityKey>();
        foreach (ReplicaEntity entity in context.World.Entities)
        {
            if (entity.Kind == EntityKind.Player && entity.Key != context.Player.Key && !entity.Key.IsEmpty)
            {
                players.Add(entity.Key);
            }
        }

        players.Sort(static (left, right) => left.CompareTo(right));
        return players;
    }
}
