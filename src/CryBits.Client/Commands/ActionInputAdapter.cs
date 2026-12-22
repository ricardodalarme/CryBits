using CryBits.Core.Math;
using CryBits.Client.Input;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Client.Commands;

/// <summary>
/// Feeds neutral action state into the focus-aware <see cref="InputRouter"/>.
/// </summary>
/// <remarks>
/// <para>
/// ADR-041 splits input into two layers: <c>CryBits.Client.Input</c> samples a device and resolves action
/// state, and this runtime owns the only focus-aware merging router. This adapter is the seam between
/// them — it translates held and pressed actions into the router's setters and adds no state of its own.
/// </para>
/// <para>
/// <see cref="Apply"/> is idempotent within one sample: the router would otherwise latch the same
/// attack press twice when two systems apply the same frame. It is still the host's job to sample once
/// per frame; applying after a new sample is how a one-shot reaches the router.
/// </para>
/// <para>
/// Movement is resolved from the held state with a fixed priority — up, down, left, right — because the
/// router carries one cardinal direction. Diagonals are the movement kernel's concern, not a frame with
/// two directions, so the choice is deterministic and does not depend on which key was pressed first.
/// </para>
/// <para>
/// The adapter never produces <see cref="InputFrame.UseItemSlot"/>. An inventory slot is chosen in the
/// UI (a click or a UI-owned shortcut) and reaches the router through
/// <see cref="InputRouter.SetItemPressed"/>; a device control must not invent one.
/// </para>
/// </remarks>
public sealed class ActionInputAdapter
{
    private readonly InputRouter _router;
    private readonly InputState _state;
    private long _appliedSample = -1;

    /// <summary>Creates an adapter over a router and action state.</summary>
    /// <param name="router">The focus-aware router to drive; must not be <see langword="null"/>.</param>
    /// <param name="state">The action state to read; must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public ActionInputAdapter(InputRouter router, InputState state)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(state);

        _router = router;
        _state = state;
    }

    /// <summary>The router this adapter drives.</summary>
    public InputRouter Router => _router;

    /// <summary>The action state this adapter reads.</summary>
    public InputState State => _state;

    /// <summary>Applies the current sample's actions to the router.</summary>
    /// <remarks>
    /// <para>
    /// The router latches one-shots until <see cref="InputRouter.Capture"/> consumes them, so calling this
    /// again for the same sample is a no-op. Held movement and the run pace are re-applied on every new
    /// sample.
    /// </para>
    /// <para>
    /// While the router is suppressed by UI focus, no one-shot is latched. This closes the race where
    /// focus flips between this call and <see cref="InputRouter.Capture"/>: an attack pressed behind a
    /// dialog cannot fire when the dialog closes. Held movement is still pushed so closing a dialog
    /// resumes walking without a new key press.
    /// </para>
    /// </remarks>
    public void Apply()
    {
        if (_appliedSample == _state.SampleCount)
        {
            return;
        }

        _appliedSample = _state.SampleCount;

        Direction? direction = ResolveDirection();
        MovementMode mode = _state.IsDown(InputAction.Run) ? MovementMode.Run : MovementMode.Walk;
        _router.SetMove(direction, mode);

        if (_router.IsSuppressed)
        {
            return;
        }

        if (_state.WasPressed(InputAction.Attack))
        {
            _router.SetAttackPressed();
        }

        for (var slot = 0; slot < InputActions.Hotbar.Length; slot++)
        {
            if (_state.WasPressed(InputActions.Hotbar[slot]))
            {
                _router.SetHotbarPressed(slot);
            }
        }
    }

    private Direction? ResolveDirection()
    {
        if (_state.IsDown(InputAction.MoveUp))
        {
            return Direction.Up;
        }

        if (_state.IsDown(InputAction.MoveDown))
        {
            return Direction.Down;
        }

        if (_state.IsDown(InputAction.MoveLeft))
        {
            return Direction.Left;
        }

        if (_state.IsDown(InputAction.MoveRight))
        {
            return Direction.Right;
        }

        return null;
    }
}
