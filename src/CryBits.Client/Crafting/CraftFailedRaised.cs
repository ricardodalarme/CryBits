using CryBits.Client.Events;
using CryBits.Content.Definitions.Crafting;
using CryBits.Core.Ids;

namespace CryBits.Client.Crafting;

/// <summary>The local player's attempt at a recipe did not succeed.</summary>
public sealed record CraftFailedRaised : ClientEvent
{
    /// <summary>Creates a recipe-failed event.</summary>
    public static CraftFailedRaised Create(ulong serverTick, EntityKey entity, ContentId<RecipeDefinition> recipe) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            RecipeId = recipe,
        };

    /// <summary>The recipe.</summary>
    public ContentId<RecipeDefinition> RecipeId { get; init; }
}
