using CryBits.Contracts.Movement;
using CryBits.Client.Commands;
using CryBits.Client.Prediction;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Movement;

namespace CryBits.Client.Tests.Prediction;

/// <summary>Client prediction replays the free movement kernel and smooths only the picture.</summary>
public sealed class PredictionQueueTests
{
    private static readonly EntityHandle Actor = new(1, 1);
    private static readonly MapId Map = new(Guid.Parse("55555555-5555-4555-8555-555555555555"));
    private static readonly MovementRules Rules = new(
        walkUnitsPerTick: 64,
        runUnitsPerTick: 128,
        diagonalCostNumerator: 3,
        diagonalCostDenominator: 2);

    private static Position Start => new(Map, new WorldPosition(512, 512), Direction.Right);

    [Fact]
    public void Predict_AppliesOneTickWithTheFreeMovementKernel()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);

        Assert.True(queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk)));

        Assert.Equal(new WorldPosition(576, 512), queue.Position.World);
        Assert.Equal(Heading.Right.Facing, queue.Position.Facing);
        Assert.Single(queue.Unacked);
    }

    [Fact]
    public void Predict_DiagonalHeadingMovesBothAxesAtTheSameSpeed()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);

        queue.Predict(PendingCommand.Move(1, Heading.FromVector(1, 1), MovementMode.Walk));

        Assert.True(queue.Position.World.X > 512);
        Assert.True(queue.Position.World.Y > 512);
        Assert.True(queue.Position.World.DistanceSquared(new WorldPosition(512, 512)) <= (long)Rules.WalkUnitsPerTick * Rules.WalkUnitsPerTick);
    }

    [Fact]
    public void Reconcile_DropsAcknowledgedInputAndReplaysTheRestFromTheServerPosition()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);
        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));
        queue.Predict(PendingCommand.Move(2, Heading.Right, MovementMode.Walk));
        queue.Predict(PendingCommand.Move(3, Heading.Right, MovementMode.Walk));
        Assert.Equal(new WorldPosition(704, 512), queue.Position.World);

        Position authoritative = Start with { World = new WorldPosition(576, 512) };
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 1);

        Assert.Equal(1, result.DroppedCommands);
        Assert.Equal(2, result.ReplayedCommands);
        Assert.False(result.CorrectionStarted);
        Assert.Equal(1u, queue.LastAckedSequence);
        Assert.Equal(2, queue.Unacked.Count);
        Assert.Equal(new WorldPosition(704, 512), queue.Position.World);
    }

    [Fact]
    public void Reconcile_StartsFromTheServerPositionAndReplaysUnackedInput()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);
        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));

        // The server is 100 units ahead (for example because of a late packet).
        Position authoritative = Start with { World = new WorldPosition(612, 512) };
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 0);

        Assert.Equal(0, result.DroppedCommands);
        Assert.Equal(1, result.ReplayedCommands);
        Assert.Equal(new WorldPosition(676, 512), queue.Position.World);
    }

    [Fact]
    public void Reconcile_HidesASmallCorrectionAndKeepsTheRealPositionExact()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);
        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));
        Assert.Equal(new WorldPosition(576, 512), queue.RenderWorldPosition);

        // A 200-unit disagreement is under the 512-unit smoothing threshold, so only the picture eases.
        Position authoritative = Start with { World = new WorldPosition(512 + 200, 512) };
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 0);

        Assert.True(result.CorrectionStarted);
        Assert.NotNull(queue.Correction);
        Assert.Equal(new WorldPosition(512 + 200 + 64, 512), queue.Position.World);
        Assert.Equal(new WorldPosition(576, 512), queue.RenderWorldPosition);

        Assert.False(queue.AdvanceVisual(75));
        WorldPosition midway = queue.RenderWorldPosition;
        Assert.NotEqual(new WorldPosition(576, 512), midway);
        Assert.NotEqual(queue.Position.World, midway);

        Assert.True(queue.AdvanceVisual(75));
        Assert.Null(queue.Correction);
        Assert.Equal(queue.Position.World, queue.RenderWorldPosition);
    }

    [Fact]
    public void Reconcile_LeavesALargeCorrectionToSnapThePictureAtOnce()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);
        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));

        Position authoritative = Start with { World = new WorldPosition(512 + WorldUnits.PerTile, 512) };
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 0);

        Assert.False(result.CorrectionStarted);
        Assert.Null(queue.Correction);
        Assert.Equal(new WorldPosition(512 + WorldUnits.PerTile + 64, 512), queue.Position.World);
        Assert.Equal(queue.Position.World, queue.RenderWorldPosition);
    }

    [Fact]
    public void ACorrection_KeepsFollowingNewInputWhileItEasesThePicture()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);
        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));

        // The server is 36 units behind the prediction after the input is replayed on top of it.
        Position authoritative = Start with { World = new WorldPosition(512 + 36, 512) };
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 0);
        Assert.True(result.CorrectionStarted);
        Assert.Equal(new WorldPosition(512 + 36 + 64, 512), queue.Position.World);
        Assert.Equal(new WorldPosition(576, 512), queue.RenderWorldPosition);

        // The next input still moves the real position, and the picture moves with it plus the easing offset.
        queue.Predict(PendingCommand.Move(2, Heading.Right, MovementMode.Walk));
        Assert.Equal(new WorldPosition(512 + 36 + 128, 512), queue.Position.World);
        Assert.Equal(new WorldPosition(512 + 36 + 128 - 36, 512), queue.RenderWorldPosition);

        Assert.False(queue.AdvanceVisual(75));
        Assert.Equal(new WorldPosition(512 + 36 + 128 - 18, 512), queue.RenderWorldPosition);

        Assert.True(queue.AdvanceVisual(75));
        Assert.Null(queue.Correction);
        Assert.Equal(queue.Position.World, queue.RenderWorldPosition);
    }

    [Fact]
    public void Reject_RemovesTheRefusedInputAndReplaysTheRest()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);
        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));
        queue.Predict(PendingCommand.Move(2, Heading.Right, MovementMode.Walk));

        Assert.True(queue.Reject(1));

        Assert.Equal(new WorldPosition(576, 512), queue.Position.World);
        Assert.NotNull(queue.Correction);
        Assert.Single(queue.Unacked);
        Assert.Equal(2u, queue.Unacked[0].Sequence);
        Assert.False(queue.Reject(99));
    }

    [Fact]
    public void Predict_IgnoresASequenceTheServerAlreadyAcknowledged()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);
        queue.Predict(PendingCommand.Move(2, Heading.Right, MovementMode.Walk));
        queue.Reconcile(Start with { World = new WorldPosition(576, 512) }, ackInputSequence: 2);

        Assert.False(queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk)));
        Assert.True(queue.Predict(PendingCommand.Move(3, Heading.Right, MovementMode.Walk)));
    }

    [Fact]
    public void Reset_ClearsPendingInputAndSnapsToTheServerPosition()
    {
        var queue = new PredictionQueue(Actor, Start, new OpenFloor(), Rules);
        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));

        Position reset = Start with { World = new WorldPosition(2048, 2048) };
        queue.Reset(reset);

        Assert.Empty(queue.Unacked);
        Assert.Equal(0u, queue.LastAckedSequence);
        Assert.Null(queue.Correction);
        Assert.Equal(reset, queue.Position);
    }

    [Fact]
    public void Predict_WalksAtTheSpeedTheStatusesGive()
    {
        var queue = new PredictionQueue(
            Actor, Start, new OpenFloor(), Rules, modifiers: () => new WalkModifiers(-50, false, false));

        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));

        Assert.Equal(new WorldPosition(544, 512), queue.Position.World);
    }

    [Fact]
    public void Predict_StaysPutWhileAStatusHoldsTheCharacter()
    {
        var queue = new PredictionQueue(
            Actor, Start, new OpenFloor(), Rules, modifiers: () => new WalkModifiers(0, true, false));

        queue.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));

        Assert.Equal(Start, queue.Position);
    }

    private sealed class OpenFloor : IWallGrid
    {
        public bool IsSolid(TilePosition tile) => false;
    }
}
