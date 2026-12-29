using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Crafting;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Crafting;

/// <summary>Which recipes a character knows.</summary>
internal static class RecipeRules
{
    /// <summary>Whether the character may see the recipe at all.</summary>
    public static bool Knows(World world, EntityHandle actor, RecipeDefinition recipe) =>
        !recipe.MustBeLearned || (world.Has<RecipeBook>(actor) && world.Read<RecipeBook>(actor).Knows(recipe.Id));

    /// <summary>Whether teaching the recipe would teach something.</summary>
    public static bool CanTeach(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        ContentId<RecipeDefinition> id
    ) =>
        content.Definitions.Recipes.TryGet(id, out var recipe)
        && recipe.MustBeLearned
        && world.Has<RecipeBook>(actor)
        && !world.Read<RecipeBook>(actor).Knows(id)
        && FreeEntry(world.Read<RecipeBook>(actor), content) >= 0;

    /// <summary>Teaches the recipe when <see cref="CanTeach"/> says it can.</summary>
    public static bool TryTeach(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        ContentId<RecipeDefinition> id
    )
    {
        if (!CanTeach(world, content, actor, id))
        {
            return false;
        }

        var book = world.Read<RecipeBook>(actor);
        using var write = world.Write<RecipeBook>(actor);
        write.Value = book.WithEntry(FreeEntry(book, content), id);
        return true;
    }

    // An entry of a recipe the game no longer has is as good as a free one.
    private static int FreeEntry(in RecipeBook book, ContentSnapshot content)
    {
        var free = book.All.IndexOf(default(ContentId<RecipeDefinition>));
        for (var index = 0; free < 0 && index < book.All.Length; index++)
        {
            if (!content.Definitions.Recipes.TryGet(book.All[index], out var recipe) || !recipe.MustBeLearned)
            {
                free = index;
            }
        }

        return free;
    }
}
