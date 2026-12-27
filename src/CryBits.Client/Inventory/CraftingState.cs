using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Crafting;

namespace CryBits.Client.Inventory;

/// <summary>The crafting place the player has open, and what they are making.</summary>
public sealed class CraftingState(ScreenContext context) : ScreenPart(context)
{
    private ContentId<CraftingStationDefinition>? _station;

    /// <summary>The open crafting place, or <see langword="null"/> when none is open.</summary>
    public ContentId<CraftingStationDefinition>? Current
    {
        get => _station;
        private set
        {
            _station = value;
            Context.Changed();
        }
    }

    /// <summary>Whether a bag slot is offered in a trade, so it cannot be used up.</summary>
    public Func<int, bool> IsOffered { get; set; } = static _ => false;

    /// <summary>What the server says is being made; empty when nothing is.</summary>
    public CraftingJob Job => Context.Self?.Get<CraftingJob>() ?? default;

    /// <summary>Closes the window and tells the server, which also stops what is being made.</summary>
    public void Leave()
    {
        if (Current is not null)
        {
            Current = null;
        }

        _ = Context.Requests.Run(async () => await Context.Session.Commands.SendModuleCommandAsync(new CloseCrafting()));
    }

    /// <summary>Stops what is being made.</summary>
    public void Stop() =>
        _ = Context.Requests.Run(async () => await Context.Session.Commands.SendModuleCommandAsync(new StopCrafting()));

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised.Subject != Context.Player.Key)
        {
            return;
        }

        switch (raised)
        {
            case CraftingOpenedRaised:
                Current = raised.StationId;
                break;
            case CraftingClosedRaised:
                Current = null;
                break;
            case CraftedRaised when Context.Content.Definitions.Recipes.TryGet(raised.RecipeId, out var recipe):
                Context.Log.Add(Context.Texts.Format("ui.crafting.made", "You made {0}.", Context.Texts.Text(recipe.Name)));
                break;
            case CraftFailedRaised when Context.Content.Definitions.Recipes.TryGet(raised.RecipeId, out var recipe):
                Context.Log.Add(Context.Texts.Format("ui.crafting.failed", "{0} did not work.", Context.Texts.Text(recipe.Name)));
                break;
        }
    }
}
