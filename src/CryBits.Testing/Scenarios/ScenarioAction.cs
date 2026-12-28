using CryBits.Core.Time;

namespace CryBits.Testing.Scenarios;

/// <summary>
/// One scheduled step of a scenario, applied at the start of its tick.
/// </summary>
/// <remarks>
/// <para>
/// Actions run after the zone begins the tick and before the system graph executes, so an action observes
/// the same world state an ingress batch would: it can create an entity, enqueue a command, stage a fact, or
/// write a scripted component value, and every system of the tick sees the result.
/// </para>
/// <para>
/// An action is immutable once built. <see cref="Describe"/> returns its canonical, culture-invariant text,
/// which is what a replay record stores in its command log; two scenarios with different actions therefore
/// have different logs even before the first hash is compared.
/// </para>
/// <para>
/// Only the scenario DSL creates actions: the apply seam is internal, so a caller cannot add an action whose
/// effect escapes the canonical log.
/// </para>
/// </remarks>
public abstract class ScenarioAction
{
    /// <summary>Initializes an action scheduled at a tick.</summary>
    /// <param name="tick">The tick the action applies at.</param>
    protected ScenarioAction(Tick tick)
    {
        Tick = tick;
    }

    /// <summary>Gets the tick the action applies at.</summary>
    public Tick Tick { get; }

    /// <summary>Returns the canonical text of the action, for the replay command log.</summary>
    /// <returns>A stable, culture-invariant description.</returns>
    public abstract string Describe();

    /// <summary>Applies the action to a world that has already begun the tick.</summary>
    /// <param name="world">The harness world the action mutates.</param>
    internal abstract void Apply(HarnessWorld world);
}
