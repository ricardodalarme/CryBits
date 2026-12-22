namespace CryBits.Client.Input;

/// <summary>
/// The action-level state of one frame, with pressed and released edges against the previous sample.
/// </summary>
/// <remarks>
/// <para>
/// Edges are computed when a sample arrives, never when an action is queried, so a host may ask
/// <see cref="WasPressed"/> as often as it likes and the answer cannot change. This is the rule that
/// keeps a key press from being consumed twice by two systems reading the same frame.
/// </para>
/// <para>
/// The first sample treats a held control as pressed: there is no previous frame to compare against, and
/// a player who holds a key while the screen loads expects the action to happen.
/// </para>
/// <para>
/// The state is device- and focus-neutral. UI focus suppression belongs to
/// <c>CryBits.Client.Commands</c> (ADR-041); this type never sees a focus source.
/// </para>
/// </remarks>
public sealed class InputState
{
    private InputActionMap _map;
    private InputSample _current = InputSample.Empty;
    private ulong _down;
    private ulong _previous;
    private bool _hasSample;

    /// <summary>Creates state over an action map.</summary>
    /// <param name="map">The map that resolves actions; must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    public InputState(InputActionMap map)
    {
        ArgumentNullException.ThrowIfNull(map);

        _map = map;
    }

    /// <summary>The action map that currently resolves samples.</summary>
    public InputActionMap Map => _map;

    /// <summary>The most recent sample, or <see cref="InputSample.Empty"/> before the first one.</summary>
    public InputSample Current => _current;

    /// <summary>The number of samples applied since construction.</summary>
    public long SampleCount { get; private set; }

    /// <summary>The pointer X of the most recent sample.</summary>
    public int MouseX => _current.MouseX;

    /// <summary>The pointer Y of the most recent sample.</summary>
    public int MouseY => _current.MouseY;

    /// <summary>The wheel delta of the most recent sample.</summary>
    public int WheelDelta => _current.WheelDelta;

    /// <summary>Applies one sample and computes the pressed and released edges.</summary>
    /// <param name="sample">The sample for this frame.</param>
    /// <remarks>
    /// Call exactly once per frame. Calling it twice makes the second frame compare against the first,
    /// which is correct only when the second call really is a later frame.
    /// </remarks>
    public void Sample(in InputSample sample)
    {
        ulong next = Resolve(_map, sample);

        _previous = _hasSample ? _down : 0UL;
        _down = next;
        _current = sample;
        _hasSample = true;
        SampleCount++;
    }

    /// <summary>Returns whether an action is held in the current sample.</summary>
    /// <param name="action">The action to query.</param>
    public bool IsDown(InputAction action) => IsSet(_down, action);

    /// <summary>Returns whether an action became held since the previous sample.</summary>
    /// <param name="action">The action to query.</param>
    public bool WasPressed(InputAction action) => IsSet(_down & ~_previous, action);

    /// <summary>Returns whether an action stopped being held since the previous sample.</summary>
    /// <param name="action">The action to query.</param>
    public bool WasReleased(InputAction action) => IsSet(_previous & ~_down, action);

    /// <summary>Swaps the action map without ending the current hold.</summary>
    /// <param name="map">The new map; must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// A reload re-resolves the last sample with the new map. Held state follows the new binding, and
    /// both edges are cleared: rebinding a key mid-hold must not synthesize a press for an action the
    /// player did not just start.
    /// </remarks>
    public void SetMap(InputActionMap map)
    {
        ArgumentNullException.ThrowIfNull(map);

        _map = map;
        ulong resolved = Resolve(map, _current);
        _down = resolved;
        _previous = resolved;
    }

    private static ulong Resolve(InputActionMap map, in InputSample sample)
    {
        ulong bits = 0;

        foreach (InputAction action in InputActions.All)
        {
            if (map.IsActive(action, sample))
            {
                bits |= 1UL << (int)action;
            }
        }

        return bits;
    }

    private static bool IsSet(ulong bits, InputAction action)
    {
        var index = (int)action;
        return index is > 0 and < 64 && (bits & (1UL << index)) != 0;
    }
}
