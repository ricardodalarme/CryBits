using CryBits.Content.Definitions;

namespace CryBits.Rendering.Atmosphere;

/// <summary>The sky as this client shows it: its time, the weather fading in and out, and lightning.</summary>
public sealed class SkyState
{
    // How long the sky takes to change its mind.
    private const double FadeSeconds = 4;

    // No two strikes closer than this, whatever the clock or the content does.
    private const double FlashGapSeconds = 1.2;

    private readonly SkyClock _clock = new();
    private object? _place;
    private long _flash = -1;
    private double _sinceFlash = FlashGapSeconds;
    private bool _struck;

    /// <summary>Seconds of the world.</summary>
    public double Seconds => _clock.Seconds;

    /// <summary>The weather that falls or is fading away.</summary>
    public WeatherDefinition? Weather { get; private set; }

    /// <summary>How much of <see cref="Weather"/> is there, from 0 to 1.</summary>
    public float Amount { get; private set; }

    /// <summary>How bright the lightning is now, from 0 to 1.</summary>
    public float Flash { get; private set; }

    /// <summary>Moves the clock on by one frame.</summary>
    public void Advance(double frameSeconds, ulong worldTick, int hertz) =>
        _clock.Advance(frameSeconds, worldTick, hertz);

    /// <summary>Moves the weather and the lightning on by one frame.</summary>
    /// <param name="frameSeconds">Real seconds since the last frame.</param>
    /// <param name="place">The map the player is on; arriving on another finds its sky as it is.</param>
    /// <param name="wanted">The weather that falls there now, or <see langword="null"/> for a clear sky.</param>
    public void Turn(double frameSeconds, object place, WeatherDefinition? wanted)
    {
        if (!ReferenceEquals(place, _place))
        {
            _place = place;
            Weather = wanted;
            Amount = wanted is null ? 0 : 1;
        }
        else if (wanted is not null)
        {
            Weather = wanted;
            Amount = (float)Math.Min(1, Amount + (frameSeconds / FadeSeconds));
        }
        else
        {
            Amount = (float)Math.Max(0, Amount - (frameSeconds / FadeSeconds));
        }

        Strike(frameSeconds);
    }

    /// <summary>Whether lightning struck since the last call, so thunder can follow.</summary>
    public bool TakeStrike()
    {
        var struck = _struck;
        _struck = false;
        return struck;
    }

    private void Strike(double frameSeconds)
    {
        _sinceFlash += frameSeconds;
        var brightness = 0f;
        if (Weather is { LightningPerMinute: > 0 } weather && Amount > 0)
        {
            brightness = WeatherField.Lightning(weather.LightningPerMinute, Seconds, out var flash);
            if (brightness > 0 && flash != _flash)
            {
                if (_sinceFlash < FlashGapSeconds)
                {
                    brightness = 0;
                }
                else
                {
                    _flash = flash;
                    _sinceFlash = 0;
                    _struck = true;
                }
            }
        }

        Flash = brightness * Amount;
    }
}
