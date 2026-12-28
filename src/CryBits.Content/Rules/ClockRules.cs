using System.Text.Json.Serialization;

namespace CryBits.Content.Rules;

/// <summary>
/// The day and night of a game. A <see langword="default"/> value has no clock: it is always day, every
/// shop is open and everyone is about.
/// </summary>
/// <remarks>Integer only, so the server and every client agree on the time of a tick.</remarks>
public readonly record struct ClockRules
{
    /// <summary>The longest day, in real minutes.</summary>
    public const int MaxDayMinutes = 1440;

    private const int MinutesPerDay = 24 * 60;

    /// <summary>Real minutes one game day lasts, or 0 for no clock.</summary>
    /// <summary>The clock of a file that names only some values.</summary>
    /// <param name="dayMinutes">Real minutes of one day; zero stops the clock.</param>
    /// <param name="startHour">The hour the world starts at.</param>
    /// <param name="dawnHour">The hour day begins.</param>
    /// <param name="duskHour">The hour night begins.</param>
    /// <param name="nightDarkness">How dark night is, in percent.</param>
    [JsonConstructor]
    public ClockRules(
        int dayMinutes = 0,
        int startHour = 8,
        int dawnHour = 6,
        int duskHour = 19,
        int nightDarkness = 75
    )
    {
        DayMinutes = dayMinutes;
        StartHour = startHour;
        DawnHour = dawnHour;
        DuskHour = duskHour;
        NightDarkness = nightDarkness;
    }

    /// <summary>Whether the values are in range. The default, with no clock, is.</summary>
    public bool IsValid =>
        this == default
        || (
            DayMinutes is >= 0 and <= MaxDayMinutes
            && StartHour is >= 0 and <= 23
            && DawnHour is >= 0 and <= 23
            && DuskHour is >= 0 and <= 23
            && NightDarkness is >= 0 and <= 100
            && DawnHour < DuskHour
        );

    public int DayMinutes { get; init; }

    /// <summary>The hour of the game when the world first starts.</summary>
    public int StartHour { get; init; }

    /// <summary>The hour the night ends.</summary>
    public int DawnHour { get; init; }

    /// <summary>The hour the night begins.</summary>
    public int DuskHour { get; init; }

    /// <summary>How dark the night is, from 0 to 100.</summary>
    public int NightDarkness { get; init; }

    /// <summary>Whether time passes.</summary>
    public bool Runs => DayMinutes > 0;

    /// <summary>The minute of the game day at a tick of the world, from 0 to 1439.</summary>
    /// <param name="worldTick">Ticks the world has run.</param>
    /// <param name="hertz">Ticks per second.</param>
    public int MinuteOfDay(ulong worldTick, int hertz)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hertz, 1);
        if (!Runs)
        {
            return 12 * 60;
        }

        var ticksPerDay = (ulong)DayMinutes * 60 * (ulong)hertz;
        var passed = (int)(worldTick % ticksPerDay * MinutesPerDay / ticksPerDay);
        return ((StartHour * 60) + passed) % MinutesPerDay;
    }

    /// <summary>Whether a minute of the day is night.</summary>
    public bool IsNight(int minute) => Runs && (minute >= DuskHour * 60 || minute < DawnHour * 60);

    /// <summary>
    /// How dark it is outdoors at a minute of the day. It gets dark through the hour before dusk and light
    /// through the hour after dawn.
    /// </summary>
    public int Darkness(int minute)
    {
        if (!Runs)
        {
            return 0;
        }

        if (IsNight(minute))
        {
            return NightDarkness;
        }

        var toDusk = (DuskHour * 60) - minute;
        var sinceDawn = minute - (DawnHour * 60);
        var night = Math.Max(Math.Max(0, 60 - toDusk), Math.Max(0, 60 - sinceDawn));
        return NightDarkness * night / 60;
    }
}
