using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Client.Runtime.Input;

/// <summary>
/// What the player is asking the character to do, sampled on one input tick.
/// </summary>
/// <remarks>
/// <para>
/// The frame is the boundary between the input layer and the command layer. It carries held state
/// (the movement direction) and pending one-shots (attack, hotbar, item); the router clears a one-shot
/// when it produces a frame, so a single key press is never consumed twice.
/// </para>
/// <para>
/// The frame deliberately carries no target and no coordinates. Attack targeting and slot validation
/// happen at the command boundary, which is where the authoritative entity is known, so a malicious or
/// stale frame cannot name an entity the client is not allowed to act on.
/// </para>
/// </remarks>
/// <param name="MoveDirection">The held movement direction, or <see langword="null"/> when idle.</param>
/// <param name="MoveMode">The pace of the held movement.</param>
/// <param name="AttackPressed">Whether the attack control was pressed since the last frame.</param>
/// <param name="UseHotbarSlot">The hotbar binding pressed since the last frame, or <see langword="null"/>.</param>
/// <param name="UseItemSlot">The inventory slot pressed since the last frame, or <see langword="null"/>.</param>
public readonly record struct InputFrame(
    Direction? MoveDirection,
    MovementMode MoveMode,
    bool AttackPressed,
    int? UseHotbarSlot,
    int? UseItemSlot)
{
    /// <summary>A frame with no input.</summary>
    public static readonly InputFrame Empty = new(null, MovementMode.Walk, false, null, null);

    /// <summary>Returns whether the frame carries no input at all.</summary>
    public bool IsEmpty =>
        MoveDirection is null && !AttackPressed && UseHotbarSlot is null && UseItemSlot is null;
}
