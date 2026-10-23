namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The validated, immutable execution plan of one phase.
/// </summary>
/// <remarks>
/// The plan is built once and never changes. Execution is a plain indexed loop over arrays: no reflection,
/// no enumeration of interfaces, no LINQ, and no allocation per tick. Each entry carries the cadence that
/// was resolved at build time, so a tick only evaluates an integer modulo.
/// </remarks>
internal sealed class SystemPhasePlan
{
    private readonly SystemDescriptor[] _systems;
    private readonly TickCadence[] _cadences;

    internal SystemPhasePlan(SystemDescriptor[] systems)
    {
        _systems = systems;
        _cadences = new TickCadence[systems.Length];

        for (var i = 0; i < systems.Length; i++)
        {
            _cadences[i] = TickCadence.EveryN(systems[i].Cadence);
        }
    }

    /// <summary>Runs every due system of the plan in plan order.</summary>
    /// <param name="context">The tick context shared by every system of the tick.</param>
    internal void Execute(in SystemContext context)
    {
        var tick = context.Tick.Tick;

        for (var i = 0; i < _systems.Length; i++)
        {
            if (!_cadences[i].IsDue(tick))
            {
                continue;
            }

            _systems[i].Instance.Execute(in context);
        }
    }
}
