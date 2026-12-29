using CryBits.Content.Definitions.Shops;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Shops;

/// <summary>
/// The shop an entity currently has open.
/// </summary>
/// <remarks>
/// <para>
/// The component is replicated but ephemeral: it mirrors a client-side view, and a reconnect rebuilds
/// it from the entity state. A default value has an empty shop and is closed, which no system can
/// mistake for an open session.
/// </para>
/// <para>
/// Always trust <see cref="IsOpen"/>, never <see cref="Open"/> or a non-empty <see cref="Shop"/> alone:
/// the flag and the identity can disagree after a partial write, and only <see cref="IsOpen"/> requires
/// both.
/// </para>
/// </remarks>
/// <param name="Shop">The open shop definition, or <see cref="ContentId{T}.Empty"/> when none is open.</param>
/// <param name="Open">Whether the shop session is open.</param>
[Component("rpg.shop_session")]
public readonly record struct ShopSession(ContentId<ShopDefinition> Shop, bool Open) : IPlaceBound<ShopSession>
{
    /// <inheritdoc />
    public static ShopSession AtNewPlace(ShopSession value) => default;

    /// <summary>Gets a value indicating whether a shop is open for this entity.</summary>
    public bool IsOpen => Open && !Shop.IsEmpty;
}
