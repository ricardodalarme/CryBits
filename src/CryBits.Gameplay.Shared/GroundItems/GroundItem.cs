using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>
/// A stack of items lying on the ground as its own entity.
/// </summary>
/// <remarks>
/// <para>
/// The component is unmanaged: the item identity is a typed <see cref="ContentId{T}"/>, the stack size an
/// <see cref="int"/>, and the expiry an authoritative tick number. A ground-item entity therefore carries
/// exactly one stack and never shares a mutable item list with the inventory that dropped it.
/// </para>
/// <para>
/// <see cref="DespawnTick"/> is the authoritative tick at which the stack expires and is removed from the
/// zone. Zero means the stack never expires; a positive value is inclusive, so the ground-item system
/// despawns the entity on that tick.
/// </para>
/// <para>
/// Clients receive <see cref="Item"/> and <see cref="Amount"/> only. A server restart does not restore a
/// transient ground item.
/// </para>
/// </remarks>
/// <param name="Item">The item definition held by the stack.</param>
/// <param name="Amount">The number of items in the stack; always positive.</param>
/// <param name="DespawnTick">The tick the stack expires on, or zero when it never expires.</param>
/// <param name="Owner">The character that earned or dropped this stack, or <see cref="EntityKey.Empty"/> when free for all.</param>
/// <param name="OwnedUntilTick">The tick at which ownership ends and anyone may take the stack, or zero for free for all.</param>
[Component("rpg.ground_item", SeenBy = Audience.Everyone)]
public readonly record struct GroundItem(
    ContentId<ItemDefinition> Item,
    int Amount,
    long DespawnTick,
    EntityKey Owner = default,
    long OwnedUntilTick = 0
) : IClientForm<GroundItem>
{
    /// <summary>Clients learn only what lies there; expiry and ownership stay on the server.</summary>
    public static GroundItem ForClients(GroundItem value) => new(value.Item, value.Amount, 0);

    /// <summary>Gets a value indicating whether this stack has expired at a tick.</summary>
    /// <param name="tick">The tick to test against.</param>
    /// <returns>
    /// <see langword="true"/> when <see cref="DespawnTick"/> is positive and not later than
    /// <paramref name="tick"/>.
    /// </returns>
    public bool IsExpiredAt(long tick) => DespawnTick > 0 && DespawnTick <= tick;

    /// <summary>Gets a value indicating whether this stack is still reserved for its owner at a tick.</summary>
    /// <param name="tick">The tick to test against.</param>
    /// <returns>
    /// <see langword="true"/> when <see cref="Owner"/> is non-empty and <see cref="OwnedUntilTick"/> is
    /// strictly later than <paramref name="tick"/>.
    /// </returns>
    public bool HasOwnerAt(long tick) => !Owner.IsEmpty && OwnedUntilTick > tick;
}
