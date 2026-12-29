using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>Pick up a ground item.</summary>
/// <param name="GroundItem">The ground item.</param>
[Command("rpg.pickup_item")]
public readonly partial record struct PickUpItem(EntityHandle GroundItem) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Required(GroundItem, nameof(GroundItem));
    }
}
