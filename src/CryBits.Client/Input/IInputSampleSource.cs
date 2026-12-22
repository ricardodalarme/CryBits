namespace CryBits.Client.Input;

/// <summary>
/// The device sampler a host provides once per frame.
/// </summary>
/// <remarks>
/// <para>
/// The source reads the real device exactly once per frame and returns a neutral
/// <see cref="InputSample"/>. A MonoGame host implements this over <c>Keyboard.GetState</c>,
/// <c>Mouse.GetState</c>, and <c>GamePad.GetState</c>; a test implements it from a list of samples; a
/// replay implements it from a recorded stream. None of those implementations leak into this package.
/// </para>
/// <para>
/// The action map, the edge state, and the focus-aware router consume the sample, so a device is never
/// polled twice for one frame and the edges are always computed against the previous frame's snapshot.
/// </para>
/// </remarks>
public interface IInputSampleSource
{
    /// <summary>Reads the current device state.</summary>
    /// <returns>One neutral sample of every device.</returns>
    InputSample Read();
}
