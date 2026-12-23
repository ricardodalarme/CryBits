using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Ecs.Spatial;
using Mining.Shared;

namespace Mining.Server;

/// <summary>Applies <see cref="KnockbackEffect"/> by moving the target along its facing.</summary>
/// <remarks>
/// The handler is deterministic and integer-only. It clamps the destination tile into the map bounds,
/// writes the new <see cref="Position"/>, and reconciles the zone spatial index before emitting the
/// effect system's applied fact.
/// </remarks>
public sealed class KnockbackHandler : IEffectHandler<KnockbackEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, KnockbackEffect effect)
    {
        if (effect.Tiles <= 0 || !context.World.Has<Position>(context.Target))
        {
            return false;
        }

        var world = context.World;
        var position = world.Read<Position>(context.Target);
        if (!context.Content.Maps.TryGet(position.Map, out var map))
        {
            return false;
        }

        var (deltaX, deltaY) = Offset(position.Facing);
        if (deltaX == 0 && deltaY == 0)
        {
            deltaX = 0;
            deltaY = 1;
        }

        var bounds = map.Definition.Bounds;
        if (bounds.IsEmpty)
        {
            return false;
        }

        var x = (int)Math.Clamp(
            (long)position.Tile.X + ((long)deltaX * effect.Tiles),
            bounds.X,
            (long)bounds.X + bounds.Width - 1);
        var y = (int)Math.Clamp(
            (long)position.Tile.Y + ((long)deltaY * effect.Tiles),
            bounds.Y,
            (long)bounds.Y + bounds.Height - 1);
        var tile = new TilePosition(x, y);
        var destination = new Position(position.Map, tile.ToWorldCenter(), position.Facing);
        if (destination == position)
        {
            return false;
        }

        using (var write = world.Write<Position>(context.Target))
        {
            write.Value = destination;
        }

        if (IsIndexed(context.Spatial, context.Target, position))
        {
            context.Spatial.Move(context.Target, position, destination, collidable: false);
        }
        else
        {
            context.Spatial.Add(context.Target, destination, collidable: false);
        }

        return true;
    }

    private static (int X, int Y) Offset(Direction facing) => facing switch
    {
        Direction.Up => (0, -1),
        Direction.Right => (1, 0),
        Direction.Down => (0, 1),
        Direction.Left => (-1, 0),
        _ => (0, 0),
    };

    private static bool IsIndexed(ZoneSpatialIndex spatial, EntityHandle handle, in Position position)
    {
        var chunk = ChunkCoord.FromTile(position.Tile);
        var handles = spatial.QueryChunk(position.Map, chunk);
        for (var index = 0; index < handles.Length; index++)
        {
            if (handles[index] == handle)
            {
                return true;
            }
        }

        return false;
    }
}
