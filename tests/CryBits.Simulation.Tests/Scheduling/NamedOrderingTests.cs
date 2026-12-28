using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Tests.Scheduling;

public sealed class NamedOrderingTests
{
    private readonly record struct Health(int Value);

    private sealed class Damage : ISystem
    {
        public void Execute(in SystemContext context) { }
    }

    private sealed class Healing : ISystem
    {
        public void Execute(in SystemContext context) { }
    }

    [Fact]
    public void A_system_can_run_after_a_name_or_a_stage()
    {
        var world = new World();
        world.Components.Register<Health>(1);

        var byName = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(
                    new Damage(),
                    writes: [typeof(Health)],
                    name: "test.damage",
                    runsAfter: ["test.healing"]
                ),
                new SystemDescriptor(new Healing(), writes: [typeof(Health)], name: "test.healing"),
            ]
        );
        var byStage = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(new Damage(), writes: [typeof(Health)], stage: "test.harm"),
                new SystemDescriptor(new Healing(), writes: [typeof(Health)], runsBefore: ["test.harm"]),
            ]
        );

        Assert.Equal([typeof(Healing), typeof(Damage)], byName.Systems.Select(s => s.SystemType));
        Assert.Equal([typeof(Healing), typeof(Damage)], byStage.Systems.Select(s => s.SystemType));
    }

    [Fact]
    public void An_unknown_name_is_refused_and_lists_the_known_ones()
    {
        var world = new World();

        var error = Assert.Throws<SystemGraphException>(() =>
            SystemGraph.Build(
                world.Components,
                [
                    new SystemDescriptor(new Damage(), runsAfter: ["test.heeling"]),
                    new SystemDescriptor(new Healing(), name: "test.healing"),
                ]
            )
        );

        Assert.Equal(SystemGraphErrorCode.UnknownOrderingTarget, error.Code);
        Assert.Contains("Known names: test.healing", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_name_in_another_phase_is_refused()
    {
        var world = new World();

        var error = Assert.Throws<SystemGraphException>(() =>
            SystemGraph.Build(
                world.Components,
                [
                    new SystemDescriptor(new Damage(), runsAfter: ["test.healing"]),
                    new SystemDescriptor(new Healing(), SystemPhase.PostSimulation, name: "test.healing"),
                ]
            )
        );

        Assert.Equal(SystemGraphErrorCode.CrossPhaseOrdering, error.Code);
    }
}
