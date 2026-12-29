using CryBits.Client.Inventory;
using CryBits.Client.Modules;
using CryBits.Client.Progression;
using CryBits.Gameplay.Shared.Crafting;

namespace CryBits.Client.Crafting;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class CraftingClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<CraftingState>(context => new CraftingState(context))
            .HandleEvent<CraftingOpenedEvent>(
                static (opened, events) =>
                    events.Publish(
                        CraftingOpenedRaised.Create(
                            (ulong)opened.Tick.Value,
                            events.KeyOf(opened.Entity),
                            opened.Station
                        )
                    )
            )
            .HandleEvent<CraftingClosedEvent>(
                static (closed, events) =>
                    events.Publish(CraftingClosedRaised.Create((ulong)closed.Tick.Value, events.KeyOf(closed.Entity)))
            )
            .HandleEvent<RecipeCheckedEvent>(
                static (checkedRecipe, events) =>
                    events.Publish(
                        RecipeCheckedRaised.Create(
                            (ulong)checkedRecipe.Tick.Value,
                            events.KeyOf(checkedRecipe.Entity),
                            checkedRecipe.Recipe,
                            checkedRecipe.Allowed
                        )
                    )
            )
            .HandleEvent<RecipeLearnedEvent>(
                static (learned, events) =>
                    events.Publish(
                        RecipeLearnedRaised.Create(
                            (ulong)learned.Tick.Value,
                            events.KeyOf(learned.Entity),
                            learned.Recipe
                        )
                    )
            )
            .HandleEvent<CraftFailedEvent>(
                static (failed, events) =>
                    events.Publish(
                        CraftFailedRaised.Create((ulong)failed.Tick.Value, events.KeyOf(failed.Entity), failed.Recipe)
                    )
            )
            .HandleEvent<ItemCraftedEvent>(
                static (made, events) =>
                    events.Publish(CraftedRaised.Create((ulong)made.Tick.Value, events.KeyOf(made.Entity), made.Recipe))
            )
            .HandleClientEvent<ProfessionLevelRaised>((gained, context) => context.State<CraftingState>().Read(gained))
            .HandleClientEvent<RecipeLearnedRaised>((learned, context) => context.State<CraftingState>().Read(learned))
            .HandleClientEvent<RecipeCheckedRaised>(
                (checkedRecipe, context) => context.State<CraftingState>().Read(checkedRecipe)
            )
            .HandleClientEvent<LevelUpRaised>((level, context) => context.State<CraftingState>().Read(level))
            .HandleClientEvent<CraftingOpenedRaised>(
                (opened, context) =>
                {
                    context.State<CraftingState>().Read(opened);
                    if (opened.Subject == context.Player.Key)
                    {
                        context.Window<InventoryWindow>().OpenBeside();
                    }
                }
            )
            .HandleClientEvent<CraftingClosedRaised>((closed, context) => context.State<CraftingState>().Read(closed))
            .HandleClientEvent<CraftedRaised>((crafted, context) => context.State<CraftingState>().Read(crafted))
            .HandleClientEvent<CraftFailedRaised>((failed, context) => context.State<CraftingState>().Read(failed));
}
