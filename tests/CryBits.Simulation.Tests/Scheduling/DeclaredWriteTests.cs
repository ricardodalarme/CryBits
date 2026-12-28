using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Tests.Scheduling;

public sealed class DeclaredWriteTests
{
    private readonly record struct Health(int Value);

    private sealed class Damage(EntityHandle target) : ISystem
    {
        public void Execute(in SystemContext context)
        {
            using var health = context.World.Write<Health>(target);
            health.Value = new Health(0);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_undeclared_write_throws_only_when_enforced(bool enforced)
    {
        var world = new World();
        world.Components.Register<Health>(1);
        var target = world.CreateExternal();
        world.Add(target, new Health(10));
        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(new Damage(target), enforceWrites: enforced)]
        );
        var tick = TickContext.Create(new Tick(1), new TickRate(20), SchedulingTestKit.Content.Revision, 1);

        var error = Record.Exception(() =>
            graph.Execute(
                new SystemContext(
                    world,
                    SchedulingTestKit.Content,
                    tick,
                    new ZoneSpatialIndex(),
                    new ZoneRandomStreams(1, new ZoneId(new Guid(1, 0, 0, new byte[8])))
                )
            )
        );

        Assert.Equal(enforced, error?.Message.Contains("typeof(Health)", StringComparison.Ordinal) ?? false);
        Assert.Equal(enforced ? 10 : 0, world.Read<Health>(target).Value);

        // The guard does not outlive the system.
        using var health = world.Write<Health>(target);
    }
}
