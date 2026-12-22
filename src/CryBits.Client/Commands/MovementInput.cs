using CryBits.Contracts.Movement.Free;

namespace CryBits.Client.Commands;

/// <summary>Turns keyboard axes and an analog stick into one movement heading.</summary>
public static class MovementInput
{
    /// <summary>The smallest stick deflection that counts as movement, in -1..1.</summary>
    public const float StickDeadzone = 0.2f;

    /// <summary>Gets the movement heading of one input frame.</summary>
    /// <param name="keyboardX">The keyboard horizontal axis: -1, 0 or 1.</param>
    /// <param name="keyboardY">The keyboard vertical axis: -1, 0 or 1, positive downward.</param>
    /// <param name="stickX">The left stick horizontal axis in -1..1, positive right.</param>
    /// <param name="stickY">The left stick vertical axis in -1..1, positive up.</param>
    /// <returns>The heading to send, or <see cref="Heading.None"/> when idle.</returns>
    /// <remarks>
    /// A keyboard direction wins when one is held, so holding two opposite keys or a drifting stick never
    /// fights a deliberate key press. Stick values inside <see cref="StickDeadzone"/> count as idle. The
    /// stick's up axis is flipped because world Y grows downward.
    /// </remarks>
    public static Heading ToHeading(int keyboardX, int keyboardY, float stickX = 0f, float stickY = 0f)
    {
        if (keyboardX != 0 || keyboardY != 0)
        {
            return Heading.FromVector(keyboardX, keyboardY);
        }

        if (!float.IsFinite(stickX) || !float.IsFinite(stickY))
        {
            return Heading.None;
        }

        double length = Math.Sqrt(((double)stickX * stickX) + ((double)stickY * stickY));
        if (length <= StickDeadzone)
        {
            return Heading.None;
        }

        return Heading.FromVector(
            (int)Math.Round(stickX * 1000.0),
            (int)Math.Round(-stickY * 1000.0));
    }
}
