using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Scheduling;
using ProgressionComponent = CryBits.Simulation.Contracts.Components.Progression;

namespace CryBits.Simulation.Tests.Systems.Core;

/// <summary>
/// A test-only Simulation-phase producer that emits one <see cref="ExperienceAwardedEvent"/> on a
/// scheduled tick.
/// </summary>
/// <remarks>
/// The real producer belongs to a later domain package. This system exists so an end-to-end tick can
/// prove the Simulation-to-PostSimulation event handoff instead of staging a generation that the next
/// phase boundary would discard.
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [typeof(ProgressionComponent)],
    After = [typeof(CryBits.Simulation.Systems.Combat.CombatSystem)],
    Cadence = 1)]
internal sealed class TestExperienceProducer : ISystem
{
    private long _tick = long.MinValue;
    private EntityHandle _entity;
    private long _amount;

    /// <summary>Schedules one award for a tick.</summary>
    /// <param name="tick">The tick the award is emitted on.</param>
    /// <param name="entity">The entity that gains experience.</param>
    /// <param name="amount">The experience amount.</param>
    internal void Schedule(long tick, EntityHandle entity, long amount)
    {
        _tick = tick;
        _entity = entity;
        _amount = amount;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Tick.Tick.Value != _tick || context.Events is null)
        {
            return;
        }

        context.Events.Emit(new ExperienceAwardedEvent(_entity, _amount, context.Tick.Tick));
    }
}
