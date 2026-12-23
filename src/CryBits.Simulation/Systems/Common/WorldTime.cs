using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Systems.Common;

/// <summary>The time of day of a tick, by the clock of the rules.</summary>
internal static class WorldTime
{
    internal static int Minute(in SystemContext context) =>
        context.Content.Rules.Clock.MinuteOfDay(context.Tick.WorldTick, context.Tick.Rate.Hertz);

    internal static int Hour(in SystemContext context) => Minute(context) / 60;
}
