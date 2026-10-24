using CryBits.Client.Runtime.Input;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using System.Collections.Immutable;

namespace CryBits.Client.Tests.Prediction;

/// <summary>Input sampling, command generation, and sequence discipline.</summary>
public sealed class CommandGeneratorTests
{
    private static readonly EntityHandle Actor = new(3, 1);

    [Fact]
    public void ShouldSample_UsesTheConfiguredRate()
    {
        var generator = new CommandGenerator(Actor, ticksPerSecond: 60, samplesPerSecond: 30);

        Assert.Equal(2, generator.SampleIntervalTicks);
        Assert.True(generator.ShouldSample(0));
        Assert.False(generator.ShouldSample(1));
        Assert.True(generator.ShouldSample(2));
        Assert.True(generator.ShouldSample(120));
    }

    [Fact]
    public void Generate_OnANonSampleTick_EmitsNothing()
    {
        var generator = new CommandGenerator(Actor);

        ImmutableArray<PendingCommand> commands = generator.Generate(1, Frame(Direction.Right));

        Assert.Empty(commands);
        Assert.Equal(0u, generator.Sequence);
    }

    [Fact]
    public void Generate_AnEmptyFrame_EmitsNothing()
    {
        var generator = new CommandGenerator(Actor);

        ImmutableArray<PendingCommand> commands = generator.Generate(0, InputFrame.Empty);

        Assert.Empty(commands);
        Assert.Equal(0u, generator.Sequence);
    }

    [Fact]
    public void Generate_EmitsOneCommandPerInputKindWithMonotonicSequences()
    {
        var generator = new CommandGenerator(Actor);
        var frame = new InputFrame(Direction.Left, MovementMode.Run, true, 2, 5);

        ImmutableArray<PendingCommand> commands = generator.Generate(0, frame);

        Assert.Equal(4, commands.Length);
        Assert.Equal([1u, 2u, 3u, 4u], commands.Select(static command => command.Sequence));

        Assert.Equal(ClientCommandKind.Move, commands[0].Kind);
        Assert.Equal(Direction.Left, commands[0].Direction);
        Assert.Equal(MovementMode.Run, commands[0].Mode);

        Assert.Equal(ClientCommandKind.Attack, commands[1].Kind);
        Assert.Equal(Direction.Left, commands[1].Direction);

        Assert.Equal(ClientCommandKind.UseHotbar, commands[2].Kind);
        Assert.Equal(2, commands[2].Slot);

        Assert.Equal(ClientCommandKind.UseItem, commands[3].Kind);
        Assert.Equal(5, commands[3].Slot);
    }

    [Fact]
    public void Sequence_IsMonotonicAcrossSamples()
    {
        var generator = new CommandGenerator(Actor);
        var seen = new List<uint>();

        for (var tick = 0; tick < 20; tick += 2)
        {
            ImmutableArray<PendingCommand> commands = generator.Generate(tick, Frame(Direction.Down));
            seen.AddRange(commands.Select(static command => command.Sequence));
        }

        Assert.Equal(10, seen.Count);
        for (var index = 1; index < seen.Count; index++)
        {
            Assert.True(seen[index] > seen[index - 1]);
        }

        Assert.Equal(10u, generator.Sequence);
    }

    [Fact]
    public void Reset_RestartsTheSequenceAtOne()
    {
        var generator = new CommandGenerator(Actor);
        generator.Generate(0, Frame(Direction.Up));

        generator.Reset();

        Assert.Equal(0u, generator.Sequence);
        ImmutableArray<PendingCommand> commands = generator.Generate(0, Frame(Direction.Up));
        Assert.Equal(1u, commands[0].Sequence);
    }

    [Fact]
    public void Generate_WhenTheSequenceIsExhausted_Throws()
    {
        var generator = new CommandGenerator(Actor, startSequence: uint.MaxValue);

        Assert.Throws<InvalidOperationException>(() => generator.Generate(0, Frame(Direction.Down)));
        Assert.Equal(uint.MaxValue, generator.Sequence);
    }

    [Fact]
    public void Configuration_IsValidated()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommandGenerator(Actor, ticksPerSecond: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommandGenerator(Actor, samplesPerSecond: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommandGenerator(Actor, ticksPerSecond: 60, samplesPerSecond: 45));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommandGenerator(EntityHandle.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommandGenerator(Actor).Generate(-1, InputFrame.Empty));
    }

    private static InputFrame Frame(Direction direction)
    {
        return new InputFrame(direction, MovementMode.Walk, false, null, null);
    }
}
