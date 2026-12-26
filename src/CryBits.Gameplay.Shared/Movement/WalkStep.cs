using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Contracts.Common;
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
            (restrictions & StatusRestriction.CannotTurn) != 0);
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
        in WalkModifiers modifiers)
    {
        var result = FreeMovementKernel.Move(walls, origin.World, CharacterBody.Box, heading, speed, CharacterBody.CornerNudge);
        var facing = modifiers.CannotTurn ? Direction.None : heading.Facing;
        return origin with { World = result.Position, Facing = facing == Direction.None ? origin.Facing : facing };
    }
}
