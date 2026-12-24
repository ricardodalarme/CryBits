using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Screens.Shared;

/// <summary>What to call an item or a character.</summary>
public sealed class EntityNames(ReplicaWorld world, Func<ContentSnapshot> content, ScreenTexts texts)
{
    /// <summary>The localized name of an item.</summary>
    /// <param name="id">The item.</param>
    public string Item(ContentId<ItemDefinition> id) =>
        content().Definitions.Items.TryGet(id, out var item)
            ? texts.Text(item.Name)
            : texts.Local("ui.item.unknown", "Unknown item");

    /// <summary>The name of a character or NPC in the replica.</summary>
    /// <param name="key">Who.</param>
    public string Of(EntityKey key)
    {
        if (!world.TryGet(key, out ReplicaEntity? entity))
        {
            return texts.Local("ui.common.someone", "Someone");
        }

        if (entity.Profile is { } profile)
        {
            return profile.Name;
        }

        return entity.Npc is { } npc && content().Definitions.Npcs.TryGet(npc, out var definition)
            ? texts.Text(definition.Name)
            : texts.Local("ui.common.someone", "Someone");
    }
}
