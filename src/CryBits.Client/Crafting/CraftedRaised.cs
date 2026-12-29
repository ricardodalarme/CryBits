using CryBits.Client.Events;
using CryBits.Content.Definitions.Crafting;
using CryBits.Core.Ids;

namespace CryBits.Client.Crafting;

/// <summary>The local player made a recipe.</summary>
public sealed record CraftedRaised : ClientEvent
{
    /// <summary>Creates a recipe-made event.</summary>
    public static CraftedRaised Create(ulong serverTick, EntityKey entity, ContentId<RecipeDefinition> recipe) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            RecipeId = recipe,
        };

    /// <summary>The recipe.</summary>
    public ContentId<RecipeDefinition> RecipeId { get; init; }
}
