using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Harness;
using CryBits.Simulation.Harness.Fakes;
using CryBits.Simulation.Harness.Invariants;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Pins the per-tick invariant checks: a real violation is detected, an injected one is reported with its
/// category and message, and a run can be configured to record violations instead of throwing.
/// </summary>
public sealed class HarnessInvariantTests
{
    /// <summary>An injected failure is reported at its tick with a clear message.</summary>
    [Fact]
    public void Injected_invariant_failure_is_reported_with_its_message()
    {
        var scenario = HarnessFixtures.Scenario(ticks: 10);
        var options = scenario.ToOptions() with
        {
            FailureHooks = [new ScriptedInvariantFailure(new Tick(3), "the synthetic probe fired")],
        };

        var world = scenario.CreateWorld(options);
        var exception = Assert.Throws<HarnessInvariantException>(() =>
        {
            world.Run(10);
        });

        Assert.Contains("the synthetic probe fired", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Injected", exception.Message, StringComparison.Ordinal);
        Assert.Contains("tick 3", exception.Message, StringComparison.Ordinal);

        var violation = Assert.Single(exception.Violations);
        Assert.Equal(InvariantCode.Injected, violation.Code);
        Assert.Equal(3L, violation.Tick.Value);
    }

    /// <summary>A failure hook that does not fire leaves the run clean.</summary>
    [Fact]
    public void Failure_hook_on_another_tick_does_not_fire()
    {
        var scenario = HarnessFixtures.Scenario(ticks: 10);
        var options = scenario.ToOptions() with
        {
            FailureHooks = [new ScriptedInvariantFailure(new Tick(99), "never fires")],
        };

        var result = scenario.CreateWorld(options).Run(10);

        Assert.Empty(result.Violations);
    }

    /// <summary>A component that references a dead entity is a detected violation, not a silent state.</summary>
    [Fact]
    public void Dangling_component_reference_is_reported()
    {
        var scenario = HarnessFixtures.Scenario(ticks: 10);
        var options = scenario.ToOptions() with { ThrowOnInvariantViolation = false };
        var world = scenario.CreateWorld(options);

        world.Run(2);

        var alice = world.FindHandle(HarnessFixtures.Alice);
        using (var write = world.World.Write<Combat>(alice))
        {
            write.Value = new Combat(new EntityHandle(999, 1), 0, 0);
        }

        var result = world.RunTick();

        Assert.Contains(result.Violations, violation => violation.Code == InvariantCode.DanglingReference);
        Assert.Contains("Combat targets the dead entity", result.Violations[0].Message, StringComparison.Ordinal);
    }

    /// <summary>A run configured not to throw still reports every violation in the result.</summary>
    [Fact]
    public void Violations_are_reported_when_throwing_is_disabled()
    {
        var scenario = HarnessFixtures.Scenario(ticks: 5);
        var options = scenario.ToOptions() with
        {
            ThrowOnInvariantViolation = false,
            FailureHooks = [new ScriptedInvariantFailure(new Tick(2), "recorded instead of thrown")],
        };

        var result = scenario.CreateWorld(options).Run(5);

        Assert.Single(result.Violations);
        Assert.Equal(2L, result.Violations[0].Tick.Value);
        Assert.Contains("recorded instead of thrown", result.Violations[0].Message, StringComparison.Ordinal);
    }

    /// <summary>Invariant messages name the code, tick, and entity, and never format with the current culture.</summary>
    [Fact]
    public void Violation_text_is_canonical()
    {
        var violation = new InvariantViolation(
            InvariantCode.ContentReference,
            new Tick(42),
            new EntityHandle(7, 2),
            "Position names a missing map.");

        Assert.Equal(
            "[ContentReference] tick 42 entity 7:2: Position names a missing map.",
            violation.ToString());
    }
}
