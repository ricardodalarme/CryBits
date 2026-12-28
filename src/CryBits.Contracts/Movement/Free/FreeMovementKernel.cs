using CryBits.Core.Math;

namespace CryBits.Contracts.Movement.Free;

/// <summary>
/// Moves a body box freely between walls. Integer only, deterministic and allocation free.
/// </summary>
public static class FreeMovementKernel
{
    /// <summary>The largest distance one call can move, which bounds the work done per call.</summary>
    public const int MaxSpeed = WorldUnits.MaxSpeedPerTick;

    /// <summary>Determines whether a body at a position overlaps no wall.</summary>
    /// <typeparam name="TWalls">The wall source.</typeparam>
    /// <param name="walls">The walls.</param>
    /// <param name="position">The centre of the body box.</param>
    /// <param name="body">The body box.</param>
    /// <returns><see langword="true"/> when every covered tile is open.</returns>
    public static bool Fits<TWalls>(TWalls walls, WorldPosition position, BodyBox body)
        where TWalls : IWallGrid
    {
        var bottom = Tile(position.Y + body.HalfHeight - 1);
        var right = Tile(position.X + body.HalfWidth - 1);
        for (var y = Tile(position.Y - body.HalfHeight); y <= bottom; y++)
        {
            for (var x = Tile(position.X - body.HalfWidth); x <= right; x++)
            {
                if (walls.IsSolid(new TilePosition(x, y)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Moves a body for one tick.</summary>
    /// <remarks>
    /// <para>
    /// The move is split into parts shorter than the body and a tile, so nothing passes through a wall.
    /// Each part moves on X and then on Y, so a body slides along walls.
    /// </para>
    /// <para>
    /// A body that is stopped by a corner while moving mostly along one axis, and that overlaps the wall
    /// by no more than <paramref name="cornerNudge"/>, is moved sideways past it instead.
    /// </para>
    /// <para>
    /// Only tiles the body newly enters are tested, so a body caught inside a closing door can still
    /// walk out of it.
    /// </para>
    /// </remarks>
    /// <typeparam name="TWalls">The wall source.</typeparam>
    /// <param name="walls">The walls, solid outside the map.</param>
    /// <param name="position">The centre of the body box.</param>
    /// <param name="body">The body box.</param>
    /// <param name="heading">The direction to move in.</param>
    /// <param name="speed">The distance to move this tick, from 0 to <see cref="MaxSpeed"/>.</param>
    /// <param name="cornerNudge">The largest corner overlap to slip past. Zero turns nudging off.</param>
    /// <returns>The new position and what was hit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The speed, body or nudge is out of range.</exception>
    public static MoveResult Move<TWalls>(
        TWalls walls,
        WorldPosition position,
        BodyBox body,
        Heading heading,
        int speed,
        int cornerNudge
    )
        where TWalls : IWallGrid
    {
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, MaxSpeed);
        ArgumentOutOfRangeException.ThrowIfNegative(cornerNudge);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(body.HalfWidth, nameof(body));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(body.HalfHeight, nameof(body));

        var (vectorX, vectorY) = heading.Vector;
        var totalX = Scaled(vectorX, speed);
        var totalY = Scaled(vectorY, speed);

        var shortestSide = Math.Min(2 * Math.Min(body.HalfWidth, body.HalfHeight), WorldUnits.PerTile);
        var parts = IntegerMath.CeilDiv(Math.Max(Math.Abs(totalX), Math.Abs(totalY)), shortestSide - 1);

        var x = position.X;
        var y = position.Y;
        var hits = MoveHits.None;
        for (var part = 1; part <= parts; part++)
        {
            var dx = Part(totalX, part, parts);
            var dy = Part(totalY, part, parts);

            var fromX = x;
            var fromY = y;
            var freeX = Sweep(walls, x, y, body.HalfWidth, body.HalfHeight, dx, vertical: false);
            var blockedX = freeX != x + dx;
            x = freeX;
            if (blockedX)
            {
                hits |= MoveHits.X;

                // "Mostly horizontal": a clear diagonal slides instead of being steered.
                if (Math.Abs(totalY) * 2 < Math.Abs(totalX))
                {
                    var shift = Nudge(
                        walls,
                        x,
                        y,
                        body.HalfWidth,
                        body.HalfHeight,
                        Math.Sign(dx),
                        cornerNudge,
                        vertical: false
                    );
                    if (shift != 0)
                    {
                        // The sideways step spends only what the wall left unused, so a nudge is never faster.
                        dy = Math.Sign(shift) * Math.Min(Math.Abs(shift), Math.Abs(dx) - Math.Abs(x - fromX));
                        hits |= MoveHits.Nudged;
                    }
                }
            }

            var freeY = Sweep(walls, y, x, body.HalfHeight, body.HalfWidth, dy, vertical: true);
            var blockedY = freeY != y + dy;
            y = freeY;
            if (blockedY)
            {
                hits |= MoveHits.Y;
                if (Math.Abs(totalX) * 2 < Math.Abs(totalY))
                {
                    var shift = Nudge(
                        walls,
                        y,
                        x,
                        body.HalfHeight,
                        body.HalfWidth,
                        Math.Sign(dy),
                        cornerNudge,
                        vertical: true
                    );
                    if (shift != 0)
                    {
                        var left = Math.Abs(dy) - Math.Abs(y - fromY) - Math.Abs(x - fromX);
                        var side = Math.Sign(shift) * Math.Min(Math.Abs(shift), Math.Max(0, left));
                        x = Sweep(walls, x, y, body.HalfWidth, body.HalfHeight, side, vertical: false);
                        hits |= MoveHits.Nudged;
                    }
                }
            }
        }

        return new MoveResult(new WorldPosition(x, y), hits);
    }

    private static int Tile(int units) => IntegerMath.FloorDiv(units, WorldUnits.PerTile);

    private static int Scaled(int component, int speed) =>
        (int)((((long)Math.Abs(component) * speed) + (Heading.Scale / 2)) / Heading.Scale) * Math.Sign(component);

    private static int Part(int total, int part, int parts) =>
        (int)(((long)total * part / parts) - ((long)total * (part - 1) / parts));

    // "Along" is the axis of movement and "across" the other one.
    private static bool IsSolid<TWalls>(TWalls walls, int along, int across, bool vertical)
        where TWalls : IWallGrid =>
        walls.IsSolid(vertical ? new TilePosition(across, along) : new TilePosition(along, across));

    private static bool IsLineOpen<TWalls>(TWalls walls, int line, int across, int halfAcross, bool vertical)
        where TWalls : IWallGrid
    {
        var last = Tile(across + halfAcross - 1);
        for (var tile = Tile(across - halfAcross); tile <= last; tile++)
        {
            if (IsSolid(walls, line, tile, vertical))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Moves along one axis, stopping flush against the first wall the leading edge enters.</summary>
    private static int Sweep<TWalls>(
        TWalls walls,
        int along,
        int across,
        int half,
        int halfAcross,
        int delta,
        bool vertical
    )
        where TWalls : IWallGrid
    {
        if (delta > 0)
        {
            var last = Tile(along + delta + half - 1);
            for (var line = Tile(along + half - 1) + 1; line <= last; line++)
            {
                if (!IsLineOpen(walls, line, across, halfAcross, vertical))
                {
                    return (line * WorldUnits.PerTile) - half;
                }
            }
        }
        else if (delta < 0)
        {
            var last = Tile(along + delta - half);
            for (var line = Tile(along - half) - 1; line >= last; line--)
            {
                if (!IsLineOpen(walls, line, across, halfAcross, vertical))
                {
                    return ((line + 1) * WorldUnits.PerTile) + half;
                }
            }
        }

        return along + delta;
    }

    /// <summary>
    /// Gets the signed sideways distance that would clear the wall ahead, or zero when there is none
    /// within reach.
    /// </summary>
    private static int Nudge<TWalls>(
        TWalls walls,
        int along,
        int across,
        int half,
        int halfAcross,
        int sign,
        int reach,
        bool vertical
    )
        where TWalls : IWallGrid
    {
        var ahead = Tile(sign > 0 ? along + half : along - half - 1);

        // Distance to put the low edge on the next tile border, or the high edge on the previous one.
        var forward = ((Tile(across - halfAcross) + 1) * WorldUnits.PerTile) - (across - halfAcross);
        var back = across + halfAcross - (Tile(across + halfAcross - 1) * WorldUnits.PerTile);

        var canForward = forward <= reach && IsLineOpen(walls, ahead, across + forward, halfAcross, vertical);
        var canBack = back <= reach && IsLineOpen(walls, ahead, across - back, halfAcross, vertical);

        if (canForward && (!canBack || forward <= back))
        {
            return forward;
        }

        return canBack ? -back : 0;
    }
}
