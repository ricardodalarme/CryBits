using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Death;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Death;

/// <summary>
/// Where a character last died, kept on <see cref="DeathLocation"/> until the character walks back there.
/// </summary>
public static class DeathPlace
{
    /// <summary>How close, in tiles, a living character has to come for the place to be forgotten.</summary>
    public const int ReachTiles = 2;

    /// <summary>Remembers where a character died, replacing any earlier place.</summary>
    public static void Record(World world, EntityHandle character, MapId map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.Has<DeathLocation>(character))
        {
            return;
        }

        using var write = world.Write<DeathLocation>(character);
        write.Value = new DeathLocation(map, tile, HasPlace: true);
    }

    /// <summary>The place a character died and has not walked back to.</summary>
    public static bool TryGet(World world, EntityHandle character, out MapId map, out TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (world.Has<DeathLocation>(character) && world.Read<DeathLocation>(character) is { HasPlace: true } place)
        {
            map = place.Map;
            tile = place.Tile;
            return true;
        }

        map = default;
        tile = default;
        return false;
    }

    /// <summary>Forgets the place.</summary>
    public static void Forget(World world, EntityHandle character)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.Has<DeathLocation>(character))
        {
            return;
        }

        using var write = world.Write<DeathLocation>(character);
        write.Value = default;
    }
}
