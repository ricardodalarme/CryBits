using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Movement.Free;
using System.Collections.Immutable;

namespace CryBits.Client.Commands;

/// <summary>
/// What a pending client command asks the server to do.
/// </summary>
public enum ClientCommandKind : byte
{
    /// <summary>Step one tile in a cardinal direction.</summary>
    Move = 0,

    /// <summary>Attack the currently selected target.</summary>
    Attack = 1,

    /// <summary>Trigger one hotbar binding.</summary>
    UseHotbar = 2,

    /// <summary>Use one inventory slot.</summary>
    UseItem = 3,
}

/// <summary>
/// One generated command, kept until the server acknowledges it.
/// </summary>
/// <remarks>
/// <para>
/// The pending command is the replayable form of a request: it carries everything the client needs to
/// reproduce the effect locally, which for movement is the direction and the pace. Attack and item
/// commands carry no target because targeting is resolved at the send boundary, so they have no local
/// effect to replay.
/// </para>
/// <para>
/// <see cref="Sequence"/> is unique and monotonic for the session, including across command kinds, so a
/// single acknowledgement can retire every command up to and including it.
/// </para>
/// </remarks>
/// <param name="Sequence">The monotonic client sequence; never zero.</param>
/// <param name="Kind">What the command asks for.</param>
/// <param name="Direction">The cardinal direction of a move command, otherwise <see cref="Direction.None"/>.</param>
/// <param name="Mode">The pace of a move command.</param>
/// <param name="Slot">The hotbar or inventory slot of a use command, otherwise ignored.</param>
/// <param name="Heading">The movement kernel heading of a move.</param>
public readonly record struct PendingCommand(
    uint Sequence,
    ClientCommandKind Kind,
    Direction Direction,
    MovementMode Mode,
    int Slot,
    byte Heading = 0)
{
    /// <summary>Creates a move command.</summary>
    /// <param name="sequence">The monotonic client sequence; never zero.</param>
    /// <param name="heading">The movement kernel heading.</param>
    /// <param name="mode">The pace.</param>
    /// <returns>The pending move command.</returns>
    public static PendingCommand Move(uint sequence, Heading heading, MovementMode mode) =>
        new(sequence, ClientCommandKind.Move, heading.Facing, mode, Slot: 0, heading.Value);

    /// <summary>Creates an attack command.</summary>
    /// <param name="sequence">The monotonic client sequence; never zero.</param>
    /// <param name="direction">The direction the character faces when attacking.</param>
    /// <returns>The pending attack command.</returns>
    public static PendingCommand Attack(uint sequence, Direction direction) =>
        new(sequence, ClientCommandKind.Attack, direction, MovementMode.Walk, Slot: 0);

    /// <summary>Creates a hotbar command.</summary>
    /// <param name="sequence">The monotonic client sequence; never zero.</param>
    /// <param name="slot">The zero-based hotbar binding.</param>
    /// <returns>The pending hotbar command.</returns>
    public static PendingCommand UseHotbar(uint sequence, int slot) =>
        new(sequence, ClientCommandKind.UseHotbar, Direction.None, MovementMode.Walk, slot);

    /// <summary>Creates an inventory-use command.</summary>
    /// <param name="sequence">The monotonic client sequence; never zero.</param>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <returns>The pending inventory-use command.</returns>
    public static PendingCommand UseItem(uint sequence, int slot) =>
        new(sequence, ClientCommandKind.UseItem, Direction.None, MovementMode.Walk, slot);
}
