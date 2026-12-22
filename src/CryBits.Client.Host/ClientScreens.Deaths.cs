using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Events;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;

namespace CryBits.Client.Host;

/// <summary>Deaths the replica shows, and why a request was refused.</summary>
public sealed partial class ClientScreens
{
    private readonly ClientRuntime _runtime;
    private readonly HashSet<EntityKey> _dead = [];

    /// <summary>What to tell the player about a refused request, or <see langword="null"/> to stay quiet.</summary>
    /// <param name="reason">Why the server refused.</param>
    public static string? Refusal(CommandRejectionReason reason) => reason switch
    {
        CommandRejectionReason.OutOfRangeTarget => "Too far away.",
        CommandRejectionReason.NotVisible => "You cannot see that.",
        CommandRejectionReason.NotEnoughCurrency => "Not enough gold.",
        CommandRejectionReason.InventoryFull => "Your bag is full.",
        _ => null,
    };

    // Snapshots replace the replica, so a death is the first frame that shows no health left.
    private void NoticeDeaths()
    {
        foreach (ReplicaEntity entity in _world.Entities)
        {
            if (entity.Vitals.MaxHp <= 0)
            {
                continue;
            }

            if (entity.Vitals.Hp > 0)
            {
                _dead.Remove(entity.Key);
            }
            else if (_dead.Add(entity.Key))
            {
                _runtime.Publish(ClientEvent.EntityDied(0, entity.Key, EntityKey.Empty));
            }
        }
    }
}
