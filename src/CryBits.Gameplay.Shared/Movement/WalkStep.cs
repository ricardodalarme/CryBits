using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Statuses;

namespace CryBits.Gameplay.Shared.Movement;

/// <summary>What the active statuses of a character change about how it walks.</summary>
/// <param name="SpeedPercent">The percentage added to the walking speed.</param>
/// <param name="CannotMove">Whether it is held in place.</param>
/// <param name="CannotTurn">Whether it keeps facing where it faces.</param>
public readonly record struct WalkModifiers(int SpeedPercent, bool CannotMove, bool CannotTurn);

/// <summary>One step of a walking character, the same on the server and in the client's prediction.</summary>
public static class WalkStep
{
    // The floor can change between two parts of a longer move, so a dash sees the walls of the floor it is on.
    private const int Stride = WorldUnits.PerTile / 4;

    /// <summary>Reads what the statuses change about walking.</summary>
    /// <param name="content">The status definitions.</param>
    /// <param name="statuses">The statuses on the character; empty slots are skipped.</param>
    public static WalkModifiers Modifiers(ContentSnapshot content, ReadOnlySpan<StatusInstance> statuses)
    {
        ArgumentNullException.ThrowIfNull(content);

        long percent = 0;
        var restrictions = StatusRestriction.None;
        foreach (var status in statuses)
        {
            if (!status.IsEmpty && content.Definitions.Statuses.TryGet(status.StatusId, out var definition))
            {
                percent += (long)definition.MoveSpeedPercent * status.Stacks;
                restrictions |= definition.Restrictions;
            }
        }

        return new WalkModifiers(
            (int)Math.Clamp(percent, -95, 300),
            (restrictions & StatusRestriction.CannotMove) != 0,
            (restrictions & StatusRestriction.CannotTurn) != 0
        );
    }

    /// <summary>A speed in world units per tick with the modifiers applied; a moving speed stays at least one.</summary>
    public static int Speed(int baseSpeed, in WalkModifiers modifiers)
    {
        if (baseSpeed <= 0)
        {
            return 0;
        }

        if (modifiers.SpeedPercent == 0)
        {
            return baseSpeed;
        }

        return (int)Math.Clamp((long)baseSpeed * (100 + modifiers.SpeedPercent) / 100, 1, int.MaxValue);
    }

    /// <summary>The speed the rules give a walking or running character, with the modifiers applied.</summary>
    public static int Speed(in MovementRules rules, MovementMode mode, in WalkModifiers modifiers) =>
        Speed(mode == MovementMode.Run ? rules.RunUnitsPerTick : rules.WalkUnitsPerTick, modifiers);

    /// <summary>
    /// Where one tick of walking ends. Whether the character is held in place is the caller's decision, so
    /// that the server can also stop what else it was doing.
    /// </summary>
    /// <param name="walls">The walls of its map, as it sees them.</param>
    /// <param name="origin">Where it stands.</param>
    /// <param name="heading">Where it wants to go.</param>
    /// <param name="speed">How far one tick takes it, already modified.</param>
    /// <param name="modifiers">What its statuses change.</param>
    public static Position Move(
        IWallGrid walls,
        in Position origin,
        Heading heading,
        int speed,
        in WalkModifiers modifiers
    )
    {
        var moved = Carry(walls, origin, heading, speed, CharacterBody.CornerNudge);
        var facing = modifiers.CannotTurn ? Direction.None : heading.Facing;
        return moved with { Facing = facing == Direction.None ? origin.Facing : facing };
    }

    /// <summary>
    /// Carries a body between the walls of its floor and onto the floor it ends up on, without turning it.
    /// </summary>
    /// <param name="walls">The walls of its map, as it sees them.</param>
    /// <param name="origin">Where it stands.</param>
    /// <param name="heading">Which way it is carried.</param>
    /// <param name="distance">How far.</param>
    /// <param name="cornerNudge">The largest corner overlap it slips past.</param>
    public static Position Carry(IWallGrid walls, in Position origin, Heading heading, int distance, int cornerNudge)
    {
        ArgumentNullException.ThrowIfNull(walls);

        var at = origin;
        var parts = Math.Max(1, IntegerMath.CeilDiv(distance, Stride));
        for (var part = 1; part <= parts; part++)
        {
            var length = (distance * part / parts) - (distance * (part - 1) / parts);
            at = CarryOnce(walls, at, heading, length, cornerNudge);
        }

        return at;
    }

    private static Position CarryOnce(
        IWallGrid walls,
        in Position origin,
        Heading heading,
        int distance,
        int cornerNudge
    )
    {
        var standing = walls.FloorsAt(origin.Tile);
        var world = FreeMovementKernel
            .Move(
                new FloorWalls<IWallGrid>(walls, origin.Floor, standing),
                origin.World,
                CharacterBody.Box,
                heading,
                distance,
                cornerNudge
            )
            .Position;
        var tile = world.ToTile();
        if (tile == origin.Tile)
        {
            return origin with { World = world };
        }

        var under = walls.FloorsAt(tile);
        var floor = Floors.After(origin.Floor, standing, under);
        // Other walls hold from here on. A body that hangs into one of them is moved clear now: the kernel only
        // tests the tiles a body newly enters, so it could otherwise walk on through the side of a bridge.
        if (floor != origin.Floor || under != standing)
        {
            world = MoveClear(new FloorWalls<IWallGrid>(walls, floor, under), world);
        }

        return origin with
        {
            World = world,
            Floor = floor,
        };
    }

    /// <summary>Moves a body whose centre is on an open tile out of the walls around that tile.</summary>
    private static WorldPosition MoveClear(FloorWalls<IWallGrid> walls, WorldPosition at)
    {
        var tile = at.ToTile();
        if (walls.IsSolid(tile))
        {
            return at;
        }

        var (halfWidth, halfHeight) = (CharacterBody.Box.HalfWidth, CharacterBody.Box.HalfHeight);
        var left = tile.X * WorldUnits.PerTile;
        var top = tile.Y * WorldUnits.PerTile;

        // Which neighbours the body reaches into, and by how much.
        var overX =
            Math.Max(left - (at.X - halfWidth), 0) - Math.Max(at.X + halfWidth - (left + WorldUnits.PerTile), 0);
        var overY =
            Math.Max(top - (at.Y - halfHeight), 0) - Math.Max(at.Y + halfHeight - (top + WorldUnits.PerTile), 0);
        var (x, y) = (at.X, at.Y);
        if (overY != 0 && walls.IsSolid(new TilePosition(tile.X, tile.Y - Math.Sign(overY))))
        {
            (y, overY) = (y + overY, 0);
        }

        if (overX != 0 && walls.IsSolid(new TilePosition(tile.X - Math.Sign(overX), tile.Y)))
        {
            (x, overX) = (x + overX, 0);
        }

        if (
            overX != 0
            && overY != 0
            && walls.IsSolid(new TilePosition(tile.X - Math.Sign(overX), tile.Y - Math.Sign(overY)))
        )
        {
            if (Math.Abs(overY) <= Math.Abs(overX))
            {
                y += overY;
            }
            else
            {
                x += overX;
            }
        }

        return new WorldPosition(x, y);
    }
}
