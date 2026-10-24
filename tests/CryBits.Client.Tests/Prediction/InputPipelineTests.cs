using CryBits.Client.Runtime.Input;
using CryBits.Client.Runtime.Prediction;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.Simulation.Contracts.Components;
using System.Collections.Immutable;

namespace CryBits.Client.Tests.Prediction;

/// <summary>
/// The end-to-end input pipeline: focus-aware input, command generation, prediction, and an acknowledgement.
/// </summary>
public sealed class InputPipelineTests
{
    private static readonly EntityHandle Actor = new(2, 1);
    private static readonly MapId Map = new(Guid.Parse("66666666-6666-4666-8666-666666666666"));
    private static readonly MovementRules Rules = new(
        walkUnitsPerTick: 256,
        runUnitsPerTick: 512,
        diagonalCostNumerator: 2,
        diagonalCostDenominator: 2);

    [Fact]
    public void HoldDirection_FlowsFromInputToPredictionAndReconcilesWithTheServer()
    {
        var focus = new MutableUiFocusSource();
        var router = new InputRouter(focus);
        var generator = new CommandGenerator(Actor, ticksPerSecond: 60, samplesPerSecond: 30);
        var collision = new FakeCollision();
        var queue = new PredictionQueue(Actor, Start(), collision, Rules);
        router.SetMove(Direction.Right, MovementMode.Walk);

        // Six ticks: input samples on ticks 0, 2, and 4, and the kernel advances once per tick.
        var generated = new List<PendingCommand>();
        for (var tick = 0; tick < 6; tick++)
        {
            if (generator.ShouldSample(tick))
            {
                foreach (PendingCommand command in generator.Generate(tick, router.Capture()))
                {
                    generated.Add(command);
                    queue.Enqueue(command);
                }
            }

            queue.AdvanceTick();
        }

        Assert.Equal(3, generated.Count);
        Assert.Equal(new uint[] { 1, 2, 3 }, generated.Select(static command => command.Sequence));
        Assert.All(generated, command => Assert.Equal(ClientCommandKind.Move, command.Kind));
        Assert.Equal(3, queue.UnackedCount);
        Assert.Equal(3u, generator.Sequence);

        // The server acknowledges the first command and reports the state it held at that point: one tick
        // of the step, mid-tile.
        var authoritative = Start() with { World = Start().World.Translate(256, 0) };
        var inFlight = new MovementView(new WorldPosition(1536, 512), Direction.Right, MovementPace.Walk, Moving: true);

        PredictionReconcileResult result = queue.Reconcile(authoritative, inFlight, ackInputSequence: 1);

        Assert.Equal(1, result.DroppedCommands);
        Assert.Equal(2, queue.UnackedCount);
        Assert.Equal(1, (int)queue.LastAckedSequence);

        // Six elapsed ticks were replayed from the acknowledged state, so the prediction is ahead of the
        // server by exactly the commands the server has not processed yet, plus the one step in flight.
        long lead = queue.Position.World.DistanceSquared(authoritative.World);
        long bound = (long)(queue.UnackedCount + 1) * WorldUnits.PerTile;
        Assert.True(lead <= bound * bound, $"lead was {lead} squared units, bound {bound * bound}");
    }

    [Fact]
    public void FocusedUi_SuppressesTheWholePipeline()
    {
        var focus = new MutableUiFocusSource(focused: true);
        var router = new InputRouter(focus);
        var generator = new CommandGenerator(Actor);
        var collision = new FakeCollision();
        var queue = new PredictionQueue(Actor, Start(), collision, Rules);

        foreach (Direction direction in new[] { Direction.Right, Direction.Down, Direction.Left })
        {
            router.SetMove(direction, MovementMode.Walk);
        }

        router.SetAttackPressed();

        ImmutableArray<PendingCommand> commands = generator.Generate(0, router.Capture());
        foreach (PendingCommand command in commands)
        {
            queue.Enqueue(command);
        }

        Assert.Empty(commands);
        Assert.Equal(0u, generator.Sequence);
        Assert.Equal(0, queue.UnackedCount);

        // Releasing the focus resumes the held direction on the next sample tick.
        focus.IsUiFocused = false;
        ImmutableArray<PendingCommand> resumed = generator.Generate(2, router.Capture());

        Assert.Single(resumed);
        Assert.Equal(Direction.Left, resumed[0].Direction);
        Assert.Equal(1u, resumed[0].Sequence);
    }

    [Fact]
    public void AttackAndHotbar_TravelAsSequencedCommandsWithoutMovingTheCharacter()
    {
        var router = new InputRouter(new MutableUiFocusSource());
        var generator = new CommandGenerator(Actor);
        var collision = new FakeCollision();
        var queue = new PredictionQueue(Actor, Start(), collision, Rules);
        router.SetAttackPressed();
        router.SetHotbarPressed(3);

        foreach (PendingCommand command in generator.Generate(0, router.Capture()))
        {
            queue.Enqueue(command);
        }

        queue.AdvanceTick();

        Assert.Equal(2, queue.UnackedCount);
        Assert.Equal(Start(), queue.Position);
        Assert.False(queue.Movement.Moving);
        Assert.Equal(new uint[] { 1, 2 }, queue.Unacked.Select(static command => command.Sequence));
        Assert.Equal(ClientCommandKind.Attack, queue.Unacked[0].Kind);
        Assert.Equal(ClientCommandKind.UseHotbar, queue.Unacked[1].Kind);
    }

    private static Position Start()
    {
        return new Position(Map, TilePosition.Zero, new WorldPosition(512, 512), Direction.Right);
    }
}
