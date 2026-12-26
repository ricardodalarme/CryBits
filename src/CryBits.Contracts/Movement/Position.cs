using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using System.Buffers;
using System.Buffers.Binary;
using CryBits.Core.Math;

namespace CryBits.Contracts.Movement;

/// <summary>
/// The authoritative placement of an entity.
/// </summary>
/// <param name="Map">The map the entity is currently placed on.</param>
/// <param name="World">The centre of the entity's feet box in world units.</param>
/// <param name="Facing">The direction the entity is facing.</param>
[Component("rpg.position", SeenBy = Audience.Everyone)]
public readonly record struct Position(MapId Map, WorldPosition World, Direction Facing) : IClientCodec<Position>
{
    // The snapshot header names the map and the client works out the tile: x, y and facing travel.
    private const int WireSize = 9;

    /// <inheritdoc />
    public static void Write(IBufferWriter<byte> writer, in Position value, ulong parts)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Span<byte> body = writer.GetSpan(WireSize);
        BinaryPrimitives.WriteInt32LittleEndian(body, value.World.X);
        BinaryPrimitives.WriteInt32LittleEndian(body[sizeof(int)..], value.World.Y);
        body[2 * sizeof(int)] = value.Facing <= Direction.Left ? (byte)value.Facing : (byte)Direction.None;
        writer.Advance(WireSize);
    }

    /// <inheritdoc />
    public static bool TryRead(ReadOnlySpan<byte> body, ref Position value)
    {
        if (body.Length != WireSize)
        {
            return false;
        }

        byte facing = body[2 * sizeof(int)];
        value = new Position(
            MapId.Empty,
            new WorldPosition(
                BinaryPrimitives.ReadInt32LittleEndian(body),
                BinaryPrimitives.ReadInt32LittleEndian(body[sizeof(int)..])),
            facing <= (byte)Direction.Left ? (Direction)facing : Direction.None);
        return true;
    }

    /// <summary>Gets the tile that contains <see cref="World"/>.</summary>
    public TilePosition Tile => World.ToTile();
}
