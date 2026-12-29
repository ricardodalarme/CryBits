using System.Collections.Immutable;
using CryBits.Client.Replication;
using CryBits.Content.Assets;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Rendering.Animation;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>Verifies that <see cref="ReplicaEntity.TravelDistanceAt"/> drives walk cycle frames across retained samples.</summary>
public sealed class ReplicaTravelDistanceTests
{
    private const int Columns = 10;
    private const int Rows = 4;
    private const int FrameWidth = 16;
    private const int FrameHeight = 16;
    private const int WorldUnitsPerPixel = 64;

    private static readonly AssetId SpriteId = new(new Guid("00000000-0000-0000-0000-0000000000e1"));
    private static readonly EntityKey Key = new(new Guid("00000000-0000-0000-0000-0000000000e2"));

    private static readonly AssetDescriptor Sheet = CreateSheet();

    /// <summary>Diagonal walks advance with distance instead of a frozen coordinate sum.</summary>
    [Theory]
    [InlineData(45, -45, 57, 1)]
    [InlineData(-45, 45, 25, 3)]
    public void Diagonal_walk_phase_advances_with_travelled_distance(int deltaX, int deltaY, byte heading, int row)
    {
        var replica = MovingReplica(
            Direction.Down,
            new MovementView(heading, MovementPace.Walk, true),
            WorldPosition.Zero
        );

        for (var tick = 0; tick <= 9; tick++)
        {
            var shown = new WorldPosition(deltaX * tick, deltaY * tick);
            if (tick > 0)
            {
                Advance(replica, shown, (ulong)(tick + 1));
            }

            var entity = replica.Entities.Single();
            var frame = CharacterAnimationPlayer.ResolveFrame(entity, Sheet, null, tick: 0, shown, WorldUnitsPerPixel);

            // Each diagonal step covers floor(sqrt(45^2 + 45^2)) = 63 world units.
            var expected = (int)((long)tick * 63 / 512 % 2);
            Assert.Equal(FrameRect(row, 2 + expected), frame);
        }
    }

    /// <summary>Moving left or up from positive coordinates advances the walk forward.</summary>
    [Theory]
    [InlineData(-64, 0, 33, 3)]
    [InlineData(0, -64, 49, 0)]
    public void Reverse_axis_walk_phase_advances_with_travelled_distance(int deltaX, int deltaY, byte heading, int row)
    {
        var start = new WorldPosition(deltaX == 0 ? 0 : 512, deltaY == 0 ? 0 : 512);
        var replica = MovingReplica(Direction.Down, new MovementView(heading, MovementPace.Walk, true), start);

        for (var tick = 0; tick <= 8; tick++)
        {
            var shown = new WorldPosition(start.X + (deltaX * tick), start.Y + (deltaY * tick));
            if (tick > 0)
            {
                Advance(replica, shown, (ulong)(tick + 1));
            }

            var entity = replica.Entities.Single();
            var frame = CharacterAnimationPlayer.ResolveFrame(entity, Sheet, null, tick: 0, shown, WorldUnitsPerPixel);

            var expected = tick == 8 ? 1 : 0;
            Assert.Equal(FrameRect(row, 2 + expected), frame);
        }
    }

    /// <summary>Turning around keeps adding distance instead of rewinding the frame phase.</summary>
    [Fact]
    public void Walk_phase_tracks_the_path_through_a_turnaround()
    {
        var replica = MovingReplica(Direction.Right, new MovementView(1, MovementPace.Walk, true), WorldPosition.Zero);

        for (var tick = 1; tick <= 16; tick++)
        {
            var x = tick <= 8 ? tick * 64 : (16 - tick) * 64;
            var shown = new WorldPosition(x, 0);
            Advance(replica, shown, (ulong)(tick + 1));

            var entity = replica.Entities.Single();
            var frame = CharacterAnimationPlayer.ResolveFrame(entity, Sheet, null, tick: 0, shown, WorldUnitsPerPixel);

            var expected = tick switch
            {
                8 => 1,
                12 => 1,
                16 => 0,
                _ => tick / 8 % 2,
            };
            Assert.Equal(FrameRect(1, 2 + expected), frame);
        }
    }

    /// <summary>The plain-sheet two-step cycle also advances by travelled distance in every direction.</summary>
    [Theory]
    [InlineData(45, -45, 57, 1)]
    [InlineData(-64, 0, 33, 3)]
    public void Plain_sheet_phase_follows_travelled_distance(int deltaX, int deltaY, byte heading, int row)
    {
        var plain = new AssetDescriptor(
            SpriteId,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8("plain-sheet"),
            48,
            64,
            0,
            0,
            0,
            [.. Enumerable.Repeat(new AnimationFrame(0, 0, 16, 16, 6), 12)]
        );
        var movement = new MovementView(heading, MovementPace.Walk, true);
        var start = deltaX < 0 ? new WorldPosition(512, 0) : WorldPosition.Zero;
        var replica = MovingReplica(Direction.Left, movement, start);
        var shown = new WorldPosition(start.X, start.Y);
        for (var tick = 1; tick <= 9; tick++)
        {
            shown = new WorldPosition(start.X + (deltaX * tick), start.Y + (deltaY * tick));
            Advance(replica, shown, (ulong)(tick + 1));
        }

        var frame = CharacterAnimationPlayer.ResolveFrame(
            replica.Entities.Single(),
            plain,
            null,
            tick: 0,
            shown,
            WorldUnitsPerPixel
        );

        // Nine diagonal ticks cover 567 units; eight left ticks cover 512 units: both reach step two.
        Assert.Equal(new RectF(32, row * FrameHeight, FrameWidth, FrameHeight), frame);
    }

    /// <summary>Replacing the newest sample on the same tick keeps travel distance consistent.</summary>
    [Fact]
    public void Same_tick_replacement_keeps_travel_distance_consistent()
    {
        var replica = MovingReplica(Direction.Right, new MovementView(1, MovementPace.Walk, true), WorldPosition.Zero);
        Advance(replica, new WorldPosition(64, 0), serverTick: 2, sequence: 2);
        Advance(replica, new WorldPosition(1000, 0), serverTick: 2, sequence: 3);

        var entity = replica.Entities.Single();

        Assert.Equal(FrameRect(1, 2), Frame(entity, shown: new WorldPosition(100, 0)));
        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(700, 0)));
    }

    /// <summary>A regressing snapshot that replaces the newest sample swaps that segment's distance.</summary>
    [Fact]
    public void Regressing_tick_replacement_keeps_travel_distance_consistent()
    {
        var replica = MovingReplica(Direction.Right, new MovementView(1, MovementPace.Walk, true), WorldPosition.Zero);
        Advance(replica, new WorldPosition(640, 0), serverTick: 5, sequence: 2);
        Advance(replica, new WorldPosition(1280, 0), serverTick: 3, sequence: 3);

        var entity = replica.Entities.Single();

        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(640, 0)));
        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(960, 0)));
    }

    /// <summary>A shown position resolves on the retained segment that contains it.</summary>
    [Fact]
    public void Travel_distance_uses_the_retained_segment_containing_the_shown_position()
    {
        var replica = MovingReplica(Direction.Right, new MovementView(1, MovementPace.Walk, true), WorldPosition.Zero);
        Advance(replica, new WorldPosition(640, 0), serverTick: 2);
        Advance(replica, new WorldPosition(1280, 0), serverTick: 3);

        var entity = replica.Entities.Single();

        // Between the two oldest retained samples: 320 units walked, not 960.
        Assert.Equal(FrameRect(1, 2), Frame(entity, shown: new WorldPosition(320, 0)));
        // Between the two newest retained samples: 960 units walked.
        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(960, 0)));
    }

    /// <summary>A zero-length segment and a shown position before it stay non-negative.</summary>
    [Fact]
    public void Travel_distance_handles_non_positive_segments_and_earlier_positions()
    {
        var replica = MovingReplica(Direction.Right, new MovementView(1, MovementPace.Walk, true), WorldPosition.Zero);
        Advance(replica, new WorldPosition(0, 0), serverTick: 2);

        var entity = replica.Entities.Single();

        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(640, 0)));
        Assert.Equal(FrameRect(1, 2), Frame(entity, shown: new WorldPosition(64, 0)));
        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(-640, 0)));
    }

    private static ReplicaWorld MovingReplica(Direction facing, MovementView movement, WorldPosition start)
    {
        var replica = new ReplicaWorld();
        var result = replica.Apply(
            new ReplicaSnapshot(
                serverTick: 1,
                snapshotSequence: 1,
                baselineSequence: 0,
                ackInputSequence: 0,
                keyframe: true,
                [
                    new ReplicaSpawn(
                        new WireEntityId(1),
                        Key,
                        EntityKind.Player,
                        ReplicaComponentSet.Of(
                            new Position(MapId.Empty, start, facing),
                            new Appearance(SpriteId, 0, 0, 0, 0),
                            new MovementState(
                                movement.Heading,
                                movement.Pace == MovementPace.Run ? MovementMode.Run : MovementMode.Walk,
                                0,
                                movement.Moving
                            )
                        )
                    ),
                ],
                updates: [],
                despawns: []
            )
        );
        if (!result.Applied)
        {
            throw new InvalidOperationException("Fixture keyframe was rejected.");
        }

        return replica;
    }

    private static void Advance(ReplicaWorld replica, WorldPosition position, ulong serverTick, uint? sequence = null)
    {
        var result = replica.Apply(
            new ReplicaSnapshot(
                serverTick,
                snapshotSequence: sequence ?? (uint)serverTick,
                baselineSequence: 1,
                ackInputSequence: 0,
                keyframe: false,
                spawns: [],
                updates:
                [
                    new ReplicaUpdate(
                        new WireEntityId(1),
                        ReplicaComponentSet.Of(new Position(MapId.Empty, position, Direction.None))
                    ),
                ],
                despawns: []
            )
        );
        if (!result.Applied)
        {
            throw new InvalidOperationException("Fixture update was rejected.");
        }
    }

    private static RectF? Frame(
        ReplicaEntity entity,
        ulong tick = 0,
        CharacterAnimationCue? cue = null,
        WorldPosition? shown = null
    ) =>
        CharacterAnimationPlayer.ResolveFrame(
            entity,
            Sheet,
            cue,
            tick,
            shown ?? new WorldPosition(0, 0),
            WorldUnitsPerPixel
        );

    private static RectF FrameRect(int row, int column) =>
        new(column * FrameWidth, row * FrameHeight, FrameWidth, FrameHeight);

    private static AssetDescriptor CreateSheet()
    {
        var frames = new List<AnimationFrame>(Columns * Rows);
        for (var row = 0; row < Rows; row++)
        {
            for (var column = 0; column < Columns; column++)
            {
                frames.Add(
                    new AnimationFrame(
                        column * FrameWidth,
                        row * FrameHeight,
                        FrameWidth,
                        FrameHeight,
                        DurationTicks: 4
                    )
                );
            }
        }

        var sheet = new SpriteSheetDefinition(
            SpriteSheetDirections.Four,
            [
                new SpriteSheetAnimation("idle", DirectionMajor(Columns, [0, 1]), loop: true, frameTicks: 4),
                new SpriteSheetAnimation("walk", DirectionMajor(Columns, [2, 3]), loop: true, frameTicks: 4),
                new SpriteSheetAnimation("run", DirectionMajor(Columns, [4, 5]), loop: true, frameTicks: 2),
                new SpriteSheetAnimation("attack", DirectionMajor(Columns, [6, 7]), loop: false, frameTicks: 2),
                new SpriteSheetAnimation("cast", DirectionMajor(Columns, [8, 9]), loop: false, frameTicks: 3),
                new SpriteSheetAnimation("hurt", DirectionMajor(Columns, [0, 1]), loop: false, frameTicks: 2),
                new SpriteSheetAnimation("death", DirectionMajor(Columns, [2, 3]), loop: false, frameTicks: 4),
            ]
        );

        return new AssetDescriptor(
            SpriteId,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8("character-animation-sheet"),
            Columns * FrameWidth,
            Rows * FrameHeight,
            0,
            0,
            0,
            [.. frames],
            sheet
        );
    }

    private static ImmutableArray<int> DirectionMajor(int columns, int[] columnsPerDirection)
    {
        var indices = new List<int>(Rows * columnsPerDirection.Length);
        for (var direction = 0; direction < Rows; direction++)
        {
            foreach (var column in columnsPerDirection)
            {
                indices.Add((direction * columns) + column);
            }
        }

        return [.. indices];
    }
}
