using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Tests.Scheduling;

/// <summary>
/// Verifies that a descriptor is an immutable, validated copy of a system's declared contract.
/// </summary>
public sealed class SystemDescriptorTests
{
    /// <summary>An anchor system used only as an ordering target.</summary>
    private sealed class DescriptorAnchor : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
        }
    }

    /// <summary>A system whose attribute declares the full contract.</summary>
    [System(
        Phase = SystemPhase.PreSimulation,
        Reads = [typeof(SchedulingPosition)],
        Writes = [typeof(SchedulingVelocity), typeof(SchedulingHealth)],
        After = [typeof(DescriptorAnchor)],
        Cadence = 2)]
    private sealed class AttributeSystem : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
        }
    }

    /// <summary>A system without the declaration attribute.</summary>
    private sealed class UndecoratedSystem : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
        }
    }

    /// <summary>Reflection reads the phase, components, ordering, and cadence of the declaration.</summary>
    [Fact]
    public void FromInstance_reads_the_attribute()
    {
        var instance = new AttributeSystem();

        var descriptor = SystemDescriptor.FromInstance(instance);

        Assert.Same(instance, descriptor.Instance);
        Assert.Equal(typeof(AttributeSystem), descriptor.SystemType);
        Assert.Equal(SystemPhase.PreSimulation, descriptor.Phase);
        Assert.Equal(2, descriptor.Cadence);
        Assert.Equal([typeof(SchedulingPosition)], descriptor.Reads);
        Assert.Equal([typeof(SchedulingVelocity), typeof(SchedulingHealth)], descriptor.Writes);
        Assert.Equal([typeof(DescriptorAnchor)], descriptor.After);
        Assert.Empty(descriptor.Before);
        Assert.Empty(descriptor.ReadWriteOverlap);
    }

    /// <summary>A system without a declaration cannot be scheduled.</summary>
    [Fact]
    public void FromInstance_rejects_a_system_without_the_attribute()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => SystemDescriptor.FromInstance(new UndecoratedSystem()));

        Assert.Contains(nameof(UndecoratedSystem), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>An explicit declaration defaults to the simulation phase, every tick, and no components.</summary>
    [Fact]
    public void Explicit_declarations_default_to_simulation_every_tick()
    {
        var descriptor = new SystemDescriptor(new UndecoratedSystem());

        Assert.Equal(SystemPhase.Simulation, descriptor.Phase);
        Assert.Equal(1, descriptor.Cadence);
        Assert.Empty(descriptor.Reads);
        Assert.Empty(descriptor.Writes);
        Assert.Empty(descriptor.After);
        Assert.Empty(descriptor.Before);
    }

    /// <summary>A type declared twice inside one list is recorded once, at its first position.</summary>
    [Fact]
    public void Duplicate_declarations_collapse()
    {
        var descriptor = new SystemDescriptor(
            new UndecoratedSystem(),
            reads: [typeof(SchedulingPosition), typeof(SchedulingHealth), typeof(SchedulingPosition)]);

        Assert.Equal([typeof(SchedulingPosition), typeof(SchedulingHealth)], descriptor.Reads);
    }

    /// <summary>A type that is both read and written is allowed and recorded.</summary>
    [Fact]
    public void A_read_write_overlap_is_recorded()
    {
        var descriptor = new SystemDescriptor(
            new UndecoratedSystem(),
            reads: [typeof(SchedulingPosition), typeof(SchedulingHealth)],
            writes: [typeof(SchedulingHealth), typeof(SchedulingVelocity)]);

        Assert.Equal([typeof(SchedulingHealth)], descriptor.ReadWriteOverlap);
    }

    /// <summary>A non-positive cadence cannot describe a schedule.</summary>
    /// <param name="cadence">The invalid cadence.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void A_non_positive_cadence_is_rejected(int cadence)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SystemDescriptor(new UndecoratedSystem(), cadence: cadence));
    }

    /// <summary>A phase value outside the declared order is rejected.</summary>
    [Fact]
    public void An_undefined_phase_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SystemDescriptor(new UndecoratedSystem(), (SystemPhase)42));
    }

    /// <summary>A null type inside a declaration is rejected instead of failing later.</summary>
    [Fact]
    public void A_null_component_declaration_is_rejected()
    {
        Assert.Throws<ArgumentException>(
            () => new SystemDescriptor(new UndecoratedSystem(), writes: [null!]));
    }

    /// <summary>The descriptor copies the declared arrays, so later mutation cannot change the contract.</summary>
    [Fact]
    public void The_declared_arrays_are_copied()
    {
        var writes = new[] { typeof(SchedulingHealth) };
        var descriptor = new SystemDescriptor(new UndecoratedSystem(), writes: writes);

        writes[0] = typeof(SchedulingPosition);

        Assert.Equal([typeof(SchedulingHealth)], descriptor.Writes);
    }

    /// <summary>The exposed lists cannot be mutated through a cast.</summary>
    [Fact]
    public void The_exposed_lists_are_read_only()
    {
        var descriptor = new SystemDescriptor(
            new UndecoratedSystem(),
            writes: [typeof(SchedulingHealth)]);

        Assert.False(descriptor.Writes is Type[]);
    }
}
