using System.Buffers;
using System.Buffers.Binary;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Contracts.Movement;

/// <summary>
/// The authoritative placement of an entity.
/// </summary>
/// <param name="Map">The map the entity is currently placed on.</param>
/// <param name="World">The centre of the entity's feet box in world units.</param>
/// <param name="Facing">The direction the entity is facing.</param>
/// <param name="Floor">The floor the entity is on; see <see cref="Floors"/>. A new place is on the ground.</param>
[Component("rpg.position", SeenBy = Audience.Everyone)]
public readonly record struct Position(MapId Map, WorldPosition World, Direction Facing, int Floor = 0)
    : IClientCodec<Position>
{
    // The snapshot header names the map and the client works out the tile: only x, y, facing and floor travel.
    // Facing and floor share the last byte, so height costs no bandwidth.
    private const int WireSize = 9;
    private const int FloorShift = 4;

    /// <inheritdoc />
    public static void Write(IBufferWriter<byte> writer, in Position value, ulong parts)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var body = writer.GetSpan(WireSize);
        BinaryPrimitives.WriteInt32LittleEndian(body, value.World.X);
        BinaryPrimitives.WriteInt32LittleEndian(body[sizeof(int)..], value.World.Y);
        var facing = (int)(value.Facing <= Direction.Left ? value.Facing : Direction.None);
        body[2 * sizeof(int)] = (byte)((value.Floor << FloorShift) | (facing & 0x0F));
        writer.Advance(WireSize);
    }

    /// <inheritdoc />
    public static bool TryRead(ReadOnlySpan<byte> body, ref Position value)
    {
        if (body.Length != WireSize)
        {
            return false;
        }

        var last = body[2 * sizeof(int)];
        var facing = last & 0x0F;
        value = new Position(
            MapId.Empty,
            new WorldPosition(
                BinaryPrimitives.ReadInt32LittleEndian(body),
                BinaryPrimitives.ReadInt32LittleEndian(body[sizeof(int)..])
            ),
            facing <= (byte)Direction.Left ? (Direction)facing : Direction.None,
            last >> FloorShift
        );
        return true;
    }

    /// <summary>Gets the tile that contains <see cref="World"/>.</summary>
    public TilePosition Tile => World.ToTile();
}
