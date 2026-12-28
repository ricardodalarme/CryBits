using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Crafting;

namespace CryBits.Client.Inventory;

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
                        ClientEvent.CraftingOpened(
                            (ulong)opened.Tick.Value,
                            events.KeyOf(opened.Entity),
                            opened.Station
                        )
                    )
            )
            .HandleEvent<CraftingClosedEvent>(
                static (closed, events) =>
                    events.Publish(ClientEvent.CraftingClosed((ulong)closed.Tick.Value, events.KeyOf(closed.Entity)))
            )
            .HandleEvent<RecipeCheckedEvent>(
                static (checkedRecipe, events) =>
                    events.Publish(
                        ClientEvent.RecipeChecked(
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
                        ClientEvent.RecipeLearned(
                            (ulong)learned.Tick.Value,
                            events.KeyOf(learned.Entity),
                            learned.Recipe
                        )
                    )
            )
            .HandleEvent<CraftFailedEvent>(
                static (failed, events) =>
                    events.Publish(
                        ClientEvent.CraftFailed((ulong)failed.Tick.Value, events.KeyOf(failed.Entity), failed.Recipe)
                    )
            )
            .HandleEvent<ItemCraftedEvent>(
                static (made, events) =>
                    events.Publish(ClientEvent.Crafted((ulong)made.Tick.Value, events.KeyOf(made.Entity), made.Recipe))
            );
}
