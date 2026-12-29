using CryBits.Client.Events;
using CryBits.Content.Definitions.Crafting;
using CryBits.Core.Ids;

namespace CryBits.Client.Crafting;

/// <summary>The server said whether the local player may make a recipe.</summary>
public sealed record RecipeCheckedRaised : ClientEvent
{
    /// <summary>Creates a recipe-checked event.</summary>
    public static RecipeCheckedRaised Create(
        ulong serverTick,
        EntityKey entity,
        ContentId<RecipeDefinition> recipe,
        bool allowed
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            RecipeId = recipe,
            Allowed = allowed,
        };

    /// <summary>The recipe.</summary>
    public ContentId<RecipeDefinition> RecipeId { get; init; }

    /// <summary>Whether the player meets what the recipe requires.</summary>
    public bool Allowed { get; init; }
}
