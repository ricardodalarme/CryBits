using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Chat;

/// <summary>Turns "/sit" into the gesture of that command, or the player's own animation of that name.</summary>
internal static class Emotes
{
    /// <summary>The animation a chat line names: empty for a gesture that only shows a balloon.</summary>
    /// <returns><see langword="null"/> when the line is ordinary chat.</returns>
    public static FixedString32? Named(ContentSnapshot content, World world, EntityHandle actor, string message)
    {
        if (message.Length < 2 || message[0] != '/' || !world.Has<Emote>(actor))
        {
            return null;
        }

        var name = message[1..].Trim().ToLowerInvariant();
        if (Defined(content, name) is { } gesture)
        {
            return FixedString32.From(gesture.Animation);
        }

        var stored = FixedString32.From(name);
        return
            !SpriteSheetDefinition.IsPlayedByGame(name) && stored.ToString() == name && Has(content, world, actor, name)
            ? stored
            : null;
    }

    /// <summary>The game's gesture with a command, or <see langword="null"/>.</summary>
    public static EmoteDefinition? Defined(ContentSnapshot content, string command)
    {
        foreach (var definition in content.Definitions.Emotes.All)
        {
            if (definition.Command == command)
            {
                return definition;
            }
        }

        return null;
    }

    // Any picture of the character's look may draw it.
    private static bool Has(ContentSnapshot content, World world, EntityHandle actor, string name)
    {
        if (!world.Has<Appearance>(actor))
        {
            return false;
        }

        var appearance = world.Read<Appearance>(actor);
        if (
            content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(actor).Class, out var found)
            && found.TryGetLook(appearance.Look.Value, out var look)
        )
        {
            foreach (var layer in look!.Layers)
            {
                if (Draws(content, layer.Sheet, name))
                {
                    return true;
                }
            }

            return false;
        }

        return Draws(content, appearance.Sprite, name);
    }

    private static bool Draws(ContentSnapshot content, AssetId sheet, string name) =>
        content.Assets.TryGet(sheet, out var asset)
        && asset.SpriteSheet is { } definition
        && definition.TryGetAnimation(name, out _);
}
