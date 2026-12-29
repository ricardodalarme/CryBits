using CryBits.Client.Events;
using CryBits.Content.Definitions.Crafting;
using CryBits.Core.Ids;

namespace CryBits.Client.Crafting;

/// <summary>The local player learned a recipe.</summary>
public sealed record RecipeLearnedRaised : ClientEvent
{
    /// <summary>Creates a recipe-learned event.</summary>
    public static RecipeLearnedRaised Create(ulong serverTick, EntityKey entity, ContentId<RecipeDefinition> recipe) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            RecipeId = recipe,
        };

    /// <summary>The recipe.</summary>
    public ContentId<RecipeDefinition> RecipeId { get; init; }
}
