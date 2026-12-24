namespace CryBits.Rendering.Atmosphere;

/// <summary>
/// Keeps flashes of the screen apart, whoever asks: lightning, or an effect. Some players are harmed by
/// flashes that follow each other quickly.
/// </summary>
public sealed class FlashGate
{
    /// <summary>The shortest time between the start of two flashes, in seconds.</summary>
    public const double GapSeconds = 1.2;

    private double _since = GapSeconds;

    /// <summary>Lets time pass.</summary>
    /// <param name="seconds">Time since the last call.</param>
    public void Advance(double seconds) => _since += Math.Max(0, seconds);

    /// <summary>Asks to start a flash now.</summary>
    /// <returns><see langword="true"/> when it may; the next one then has to wait.</returns>
    public bool TryFlash()
    {
        if (_since < GapSeconds)
        {
            return false;
        }

        _since = 0;
        return true;
    }
}
