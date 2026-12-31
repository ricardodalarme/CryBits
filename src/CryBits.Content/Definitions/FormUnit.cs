namespace CryBits.Content.Definitions;

/// <summary>
/// What a number of a definition counts. The editor shows it in the unit a person thinks in; the stored number
/// does not change.
/// </summary>
public enum FormUnit
{
    /// <summary>A plain number.</summary>
    None,

    /// <summary>Simulation ticks, shown as seconds.</summary>
    Ticks,

    /// <summary>Milliseconds, shown as seconds.</summary>
    Milliseconds,

    /// <summary>Seconds.</summary>
    Seconds,

    /// <summary>A percentage.</summary>
    Percent,

    /// <summary>Real minutes.</summary>
    Minutes,

    /// <summary>Hours of the day.</summary>
    Hours,

    /// <summary>Parts of a thousand, shown as a percentage.</summary>
    PerMille,

    /// <summary>Art pixels.</summary>
    Pixels,

    /// <summary>Art pixels each second.</summary>
    PixelsPerSecond,

    /// <summary>Map tiles.</summary>
    Tiles,

    /// <summary>World units each tick, shown as tiles per second.</summary>
    Speed,
}
