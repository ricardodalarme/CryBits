using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Client.Commands;

/// <summary>
/// Merges the keyboard, mouse, and gamepad into one frame and suppresses gameplay input while a UI
/// surface owns the focus.
/// </summary>
/// <remarks>
/// <para>
/// The router keeps raw held state and pending one-shots. <see cref="Capture"/> produces the frame for
/// one sample tick and consumes the one-shots, so a press is delivered exactly once even when several
/// sample ticks are skipped.
/// </para>
/// <para>
/// While <see cref="IInputFocusSource.IsUiFocused"/> is true, <see cref="Capture"/> returns an empty
/// frame and clears the pending one-shots. Held movement is intentionally kept: closing a dialog
/// resumes walking without the player pressing the key again, and the press that closed the dialog can
/// never leak into the world.
/// </para>
/// <para>
/// The router never reads a clock and never allocates. The host decides when a sample tick happens.
/// </para>
/// <para>
/// This is the only focus-aware merging router in the client (ADR-041). <c>CryBits.Client.Input</c> owns
/// backend sampling and action maps and exposes neutral action state; this router is the seam where
/// those neutral samples, the keyboard, the mouse, and the gamepad become one <see cref="InputFrame"/>,
/// and where UI focus is honoured. `CryBits.Client.Input` must never reference a client runtime type: the
/// dependency points from the runtime to the input package, never back. W8-F binds the backends to
/// <see cref="SetMove"/>, <see cref="SetAttackPressed"/>, <see cref="SetHotbarPressed"/>, and
/// <see cref="SetItemPressed"/> and supplies the focus source; it must not add a second router.
/// </para>
/// </remarks>
public sealed class InputRouter
{
    private readonly IInputFocusSource _focus;
    private Direction? _moveDirection;
    private MovementMode _moveMode = MovementMode.Walk;
    private bool _attackPressed;
    private int? _hotbarSlot;
    private int? _itemSlot;

    /// <summary>Creates a router.</summary>
    /// <param name="focus">The UI focus source the router consults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="focus"/> is <see langword="null"/>.</exception>
    public InputRouter(IInputFocusSource focus)
    {
        ArgumentNullException.ThrowIfNull(focus);

        _focus = focus;
    }

    /// <summary>Returns whether gameplay input is currently suppressed.</summary>
    public bool IsSuppressed => _focus.IsUiFocused;

    /// <summary>The held movement direction, regardless of focus.</summary>
    public Direction? MoveDirection => _moveDirection;

    /// <summary>The held movement pace, regardless of focus.</summary>
    public MovementMode MoveMode => _moveMode;

    /// <summary>Sets the held movement, or clears it when <paramref name="direction"/> is <see langword="null"/>.</summary>
    /// <param name="direction">The held cardinal direction, or <see langword="null"/> when idle.</param>
    /// <param name="mode">The pace of the held movement.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="direction"/> is not cardinal and not <see langword="null"/>, or
    /// <paramref name="mode"/> is not a defined <see cref="MovementMode"/>.
    /// </exception>
    public void SetMove(Direction? direction, MovementMode mode)
    {
        if (direction is { } value)
        {
            ArgumentOutOfRangeException.ThrowIfZero((int)value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan((int)value, (int)Direction.Left);
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan((int)mode, (int)MovementMode.Run);

        _moveDirection = direction;
        _moveMode = mode;
    }

    /// <summary>Latches an attack press.</summary>
    public void SetAttackPressed() => _attackPressed = true;

    /// <summary>Latches a hotbar binding press.</summary>
    /// <param name="slot">The zero-based hotbar binding; must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is negative.</exception>
    public void SetHotbarPressed(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);

        _hotbarSlot = slot;
    }

    /// <summary>Latches an inventory slot press.</summary>
    /// <param name="slot">The zero-based inventory slot; must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is negative.</exception>
    public void SetItemPressed(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);

        _itemSlot = slot;
    }

    /// <summary>Produces the frame for one sample tick.</summary>
    /// <returns>The frame to feed the command generator.</returns>
    /// <remarks>
    /// The returned frame is a snapshot of the pending input; the one-shots are cleared. A suppressed
    /// capture clears the one-shots without producing a frame, so a press that happened while the UI was
    /// focused is dropped instead of firing later.
    /// </remarks>
    public InputFrame Capture()
    {
        if (_focus.IsUiFocused)
        {
            ClearOneShots();
            return InputFrame.Empty;
        }

        var frame = new InputFrame(_moveDirection, _moveMode, _attackPressed, _hotbarSlot, _itemSlot);
        ClearOneShots();
        return frame;
    }

    /// <summary>Drops every pending one-shot and the held movement.</summary>
    /// <remarks>Called on a lost focus, a reconnect, or a zone change.</remarks>
    public void Clear()
    {
        ClearOneShots();
        _moveDirection = null;
        _moveMode = MovementMode.Walk;
    }

    private void ClearOneShots()
    {
        _attackPressed = false;
        _hotbarSlot = null;
        _itemSlot = null;
    }
}
