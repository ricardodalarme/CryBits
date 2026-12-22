using CryBits.Core.Collections;
using CryBits.Simulation.Ecs;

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
    private readonly WriteGuard?[] _guards;

    internal SystemPhasePlan(SystemDescriptor[] systems, ComponentRegistry components)
    {
        _systems = systems;
        _cadences = new TickCadence[systems.Length];
        _guards = new WriteGuard?[systems.Length];

        for (var i = 0; i < systems.Length; i++)
        {
            _cadences[i] = TickCadence.EveryN(systems[i].Cadence);
            if (systems[i].EnforceWrites)
            {
                _guards[i] = Guard(systems[i], components);
            }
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

            context.World.Guard = _guards[i];
            try
            {
                _systems[i].Instance.Execute(in context);
            }
            catch (Exception exception)
            {
                // Named for the host's fault report; the exception itself is unchanged.
                exception.Data[SystemGraph.FaultedSystemKey] =
                    _systems[i].Name ?? _systems[i].SystemType.Name;
                throw;
            }
            finally
            {
                context.World.Guard = null;
            }
        }
    }

    private static WriteGuard Guard(SystemDescriptor system, ComponentRegistry components)
    {
        var allowed = default(BitSet256);
        foreach (var column in components.All)
        {
            if (system.Writes.Contains(column.ComponentType))
            {
                allowed.Set(column.Id);
            }
        }

        return new WriteGuard(system.SystemType, allowed);
    }
}
