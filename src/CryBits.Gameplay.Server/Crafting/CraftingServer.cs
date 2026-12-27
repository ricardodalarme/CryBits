using CryBits.Gameplay.Shared.Crafting;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Crafting;

/// <summary>The server part of this feature's wire: who is told what happened.</summary>
public sealed class CraftingServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent<CraftingOpenedEvent>(static (in CraftingOpenedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity))
            .SendEvent<CraftingClosedEvent>(static (in CraftingClosedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity))
            .SendEvent<RecipeCheckedEvent>(static (in RecipeCheckedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity))
            .SendEvent<RecipeLearnedEvent>(static (in RecipeLearnedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity))
            .SendEvent<CraftFailedEvent>(static (in CraftFailedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity))
            .SendEvent<ItemCraftedEvent>(static (in ItemCraftedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity));
    }
}
