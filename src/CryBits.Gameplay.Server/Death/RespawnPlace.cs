using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Death;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Death;

/// <summary>
/// Where a character chose to return after dying, such as at a respawn shrine, kept on
/// <see cref="RespawnLocation"/>.
/// </summary>
public static class RespawnPlace
{
    /// <summary>Remembers where a character returns after dying, replacing any earlier place.</summary>
    public static bool Record(World world, EntityHandle character, MapId map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.Has<RespawnLocation>(character))
        {
            return false;
        }

        using var write = world.Write<RespawnLocation>(character);
        write.Value = new RespawnLocation(map, tile, HasPlace: true);
        return true;
    }

    /// <summary>Reads the character's saved respawn place, when one was recorded.</summary>
    public static bool TryGet(World world, EntityHandle character, out MapId map, out TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (world.Has<RespawnLocation>(character) && world.Read<RespawnLocation>(character) is { HasPlace: true } place)
        {
            map = place.Map;
            tile = place.Tile;
            return true;
        }

        map = default;
        tile = default;
        return false;
    }

    /// <summary>Clears any saved respawn place so the character returns to its class start again.</summary>
    public static void Forget(World world, EntityHandle character)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.Has<RespawnLocation>(character))
        {
            return;
        }

        using var write = world.Write<RespawnLocation>(character);
        write.Value = default;
    }
}
