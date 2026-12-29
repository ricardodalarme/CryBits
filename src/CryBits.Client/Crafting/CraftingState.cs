using CryBits.Client.Chat;
using CryBits.Client.Progression;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Professions;

namespace CryBits.Client.Crafting;

/// <summary>The crafting place the player has open, and what they are making.</summary>
public sealed class CraftingState(ScreenContext context) : ScreenPart(context)
{
    private readonly HashSet<ContentId<RecipeDefinition>> _locked = [];

    /// <summary>The open crafting place, or <see langword="null"/> when none is open.</summary>
    public ContentId<CraftingStationDefinition>? Current
    {
        get;
        private set
        {
            field = value;
            Context.Changed();
        }
    }

    /// <summary>Whether a bag slot is offered in a trade, so it cannot be used up.</summary>
    public Func<int, bool> IsOffered { get; set; } = static _ => false;

    /// <summary>What the server says is being made; empty when nothing is.</summary>
    public CraftingJob Job => Context.Self?.Get<CraftingJob>() ?? default;

    /// <summary>The player's level in a profession, and the experience into it and to the next; zero at the highest.</summary>
    public (int Level, long Into, long Step) Practice(ProfessionDefinition profession)
    {
        var experience = Context.Self?.Get<ProfessionBook>().Experience(profession.Id) ?? 0;
        var level = ProfessionRules.Level(profession, experience);
        var start = ProfessionRules.ExperienceFor(profession, level);
        var step = level < profession.MaxLevel ? ProfessionRules.ExperienceFor(profession, level + 1) - start : 0;
        return (level, experience - start, step);
    }

    /// <summary>The recipes the player has learned.</summary>
    public RecipeBook Learned => Context.Self?.Get<RecipeBook>() ?? default;

    /// <summary>Whether the player may see a recipe: it needs no learning, or they learned it.</summary>
    public bool Knows(RecipeDefinition recipe) => !recipe.MustBeLearned || Learned.Knows(recipe.Id);

    /// <summary>Whether the server said the player does not meet what a recipe requires.</summary>
    public bool IsLocked(ContentId<RecipeDefinition> recipe) => _locked.Contains(recipe);

    /// <summary>Asks the server which recipes within reach the player may make.</summary>
    public void Check() =>
        _ = Context.Requests.Run(async () => await Context.Session.Commands.SendModuleCommandAsync(new CheckRecipes()));

    /// <summary>Closes the window and tells the server, which also stops what is being made.</summary>
    public void Leave()
    {
        if (Current is not null)
        {
            Current = null;
        }

        _ = Context.Requests.Run(async () =>
            await Context.Session.Commands.SendModuleCommandAsync(new CloseCrafting())
        );
    }

    /// <summary>Stops what is being made.</summary>
    public void Stop() =>
        _ = Context.Requests.Run(async () => await Context.Session.Commands.SendModuleCommandAsync(new StopCrafting()));

    internal void Read(ProfessionLevelRaised gained)
    {
        if (gained.Subject != Context.Player.Key)
        {
            return;
        }

        if (!Context.Content.Definitions.Professions.TryGet(gained.ProfessionId, out var profession))
        {
            return;
        }

        Context
            .State<ChatLog>()
            .Add(
                Context.Texts.Format(
                    "ui.profession.up",
                    "{0} is now level {1}.",
                    Context.Texts.Text(profession.Name),
                    gained.Level
                )
            );
        Context.Changed();
    }

    internal void Read(RecipeLearnedRaised learned)
    {
        if (
            learned.Subject != Context.Player.Key
            || !Context.Content.Definitions.Recipes.TryGet(learned.RecipeId, out var taught)
        )
        {
            return;
        }

        var lesson = Context.Texts.Format(
            "ui.crafting.learned",
            "You learned how to make {0}.",
            Context.Texts.Text(taught.Name)
        );
        Context.State<ChatLog>().Add(lesson);
        Context.State<ChatLog>().Announce(lesson);
        Check();
    }

    internal void Read(RecipeCheckedRaised checkedRecipe)
    {
        if (checkedRecipe.Subject != Context.Player.Key)
        {
            return;
        }

        _ = checkedRecipe.Allowed ? _locked.Remove(checkedRecipe.RecipeId) : _locked.Add(checkedRecipe.RecipeId);
        Context.Changed();
    }

    internal void Read(LevelUpRaised levelUp)
    {
        if (levelUp.Subject == Context.Player.Key && Current is not null)
        {
            Check();
        }
    }

    internal void Read(CraftingOpenedRaised opened)
    {
        if (opened.Subject == Context.Player.Key)
        {
            Current = opened.StationId;
            Check();
        }
    }

    internal void Read(CraftingClosedRaised closed)
    {
        if (closed.Subject == Context.Player.Key)
        {
            Current = null;
        }
    }

    internal void Read(CraftedRaised crafted)
    {
        if (
            crafted.Subject != Context.Player.Key
            || !Context.Content.Definitions.Recipes.TryGet(crafted.RecipeId, out var recipe)
        )
        {
            return;
        }

        Context
            .State<ChatLog>()
            .Add(Context.Texts.Format("ui.crafting.made", "You made {0}.", Context.Texts.Text(recipe.Name)));
        Check();
    }

    internal void Read(CraftFailedRaised failed)
    {
        if (
            failed.Subject != Context.Player.Key
            || !Context.Content.Definitions.Recipes.TryGet(failed.RecipeId, out var recipe)
        )
        {
            return;
        }

        Context
            .State<ChatLog>()
            .Add(Context.Texts.Format("ui.crafting.failed", "{0} did not work.", Context.Texts.Text(recipe.Name)));
    }
}
