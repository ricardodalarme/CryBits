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
            .SendEvent(
                static (in CraftingOpenedEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in CraftingClosedEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in RecipeCheckedEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in RecipeLearnedEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in CraftFailedEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in ItemCraftedEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            );
    }
}
