namespace CryBits.Simulation.Scheduling;

/// <summary>The time of day of a tick, by the clock of the rules.</summary>
public static class WorldTime
{
    /// <summary>The minute of the day, from 0 to 1439, of the tick a system runs in.</summary>
    /// <param name="context">The tick the system runs in.</param>
    public static int Minute(in SystemContext context) =>
        context.Content.Rules.Clock.MinuteOfDay(context.Tick.WorldTick, context.Tick.Rate.Hertz);

    /// <summary>The hour of the day, from 0 to 23, of the tick a system runs in.</summary>
    /// <param name="context">The tick the system runs in.</param>
    public static int Hour(in SystemContext context) => Minute(context) / 60;
}
