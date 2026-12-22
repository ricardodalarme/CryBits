using CryBits.Content.Assets;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Animation;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Tests.Animation;

/// <summary>GPU-free tests for animation selection, direction, timing, and fallback.</summary>
public sealed class CharacterAnimationTests
{
    private const int Columns = 10;
    private const int Rows = 4;
    private const int FrameWidth = 16;
    private const int FrameHeight = 16;
    private const int WorldUnitsPerPixel = 64;

    private static readonly AssetId SpriteId = new(new Guid("00000000-0000-0000-0000-0000000000e1"));
    private static readonly EntityKey Key = new(new Guid("00000000-0000-0000-0000-0000000000e2"));

    private static readonly AssetDescriptor Sheet = CreateSheet();

    /// <summary>Replicated movement picks idle, walk, and run clips.</summary>
    [Fact]
    public void Select_uses_movement_state_for_idle_walk_and_run()
    {
        ReplicaEntity standing = Entity(Direction.Down);
        ReplicaEntity walking = Entity(Direction.Down, movement: new MovementView(17, MovementPace.Walk, true));
        ReplicaEntity running = Entity(Direction.Down, movement: new MovementView(17, MovementPace.Run, true));

        Assert.Equal(
            CharacterAnimation.Idle,
            CharacterAnimationSelector.Select(standing, Sheet));
        Assert.Equal(
            CharacterAnimation.Walk,
            CharacterAnimationSelector.Select(walking, Sheet));
        Assert.Equal(
            CharacterAnimation.Run,
            CharacterAnimationSelector.Select(running, Sheet));
    }

    /// <summary>Vitals below zero health select the death clip over movement.</summary>
    [Fact]
    public void Select_prefers_death_when_health_is_gone()
    {
        ReplicaEntity dead = Entity(
            Direction.Down,
            movement: new MovementView(17, MovementPace.Run, true),
            vitals: new VitalsView(Hp: 0, Mp: 0, MaxHp: 30, MaxMp: 0));
        ReplicaEntity alive = Entity(
            Direction.Down,
            vitals: new VitalsView(Hp: 1, Mp: 0, MaxHp: 30, MaxMp: 0));

        Assert.Equal(CharacterAnimation.Death, CharacterAnimationSelector.BaseState(dead));
        Assert.Equal(CharacterAnimation.Death, CharacterAnimationSelector.Select(dead, Sheet));
        Assert.Equal(CharacterAnimation.Idle, CharacterAnimationSelector.Select(alive, Sheet));
    }

    /// <summary>Event cues play attack, cast, hurt and death for their authored duration.</summary>
    [Fact]
    public void Cues_play_for_their_clip_duration_then_return_to_state()
    {
        ReplicaEntity entity = Entity(Direction.Down);
        var attack = new CharacterAnimationCue(CharacterAnimation.Attack, 10);
        var cast = new CharacterAnimationCue(CharacterAnimation.Cast, 10);
        var hurt = new CharacterAnimationCue(CharacterAnimation.Hurt, 10);
        var death = new CharacterAnimationCue(CharacterAnimation.Death, 10);

        Assert.Equal(CharacterAnimation.Attack, CharacterAnimationSelector.Select(entity, Sheet, attack, 10));
        Assert.Equal(CharacterAnimation.Attack, CharacterAnimationSelector.Select(entity, Sheet, attack, 13));
        Assert.Equal(CharacterAnimation.Idle, CharacterAnimationSelector.Select(entity, Sheet, attack, 14));

        Assert.Equal(CharacterAnimation.Cast, CharacterAnimationSelector.Select(entity, Sheet, cast, 12));
        Assert.Equal(CharacterAnimation.Idle, CharacterAnimationSelector.Select(entity, Sheet, cast, 16));

        Assert.Equal(CharacterAnimation.Hurt, CharacterAnimationSelector.Select(entity, Sheet, hurt, 11));
        Assert.Equal(CharacterAnimation.Hurt, CharacterAnimationSelector.Select(entity, Sheet, hurt, 13));
        Assert.Equal(CharacterAnimation.Idle, CharacterAnimationSelector.Select(entity, Sheet, hurt, 14));

        Assert.Equal(CharacterAnimation.Death, CharacterAnimationSelector.Select(entity, Sheet, death, 11));
        Assert.Equal(CharacterAnimation.Idle, CharacterAnimationSelector.Select(entity, Sheet, death, 18));
    }

    /// <summary>An idle clip loops through its frames on the shared tick clock.</summary>
    [Fact]
    public void Idle_frame_follows_the_shared_clock_and_loops()
    {
        ReplicaEntity entity = Entity(Direction.Down);

        Assert.Equal(FrameRect(2, 0), Frame(entity, tick: 0));
        Assert.Equal(FrameRect(2, 0), Frame(entity, tick: 3));
        Assert.Equal(FrameRect(2, 1), Frame(entity, tick: 4));
        Assert.Equal(FrameRect(2, 0), Frame(entity, tick: 8));
    }

    /// <summary>Attack frames use the cue start tick and play once before returning to idle.</summary>
    [Fact]
    public void Attack_animation_advances_from_the_cue_tick()
    {
        ReplicaEntity entity = Entity(Direction.Down);
        var cue = new CharacterAnimationCue(CharacterAnimation.Attack, 10);

        Assert.Equal(FrameRect(2, 6), Frame(entity, tick: 10, cue: cue));
        Assert.Equal(FrameRect(2, 7), Frame(entity, tick: 12, cue: cue));

        // Attack lasts 4 ticks; at tick 14 the entity is idle again.
        Assert.Equal(Frame(entity, tick: 14), Frame(entity, tick: 14, cue: cue));
    }

    /// <summary>Cast and hurt frames resolve from their own clips and durations.</summary>
    [Fact]
    public void Cast_and_hurt_frames_use_their_clips()
    {
        ReplicaEntity entity = Entity(Direction.Down);
        var cast = new CharacterAnimationCue(CharacterAnimation.Cast, 10);
        var hurt = new CharacterAnimationCue(CharacterAnimation.Hurt, 10);

        Assert.Equal(FrameRect(2, 8), Frame(entity, tick: 10, cue: cast));
        Assert.Equal(FrameRect(2, 9), Frame(entity, tick: 13, cue: cast));
        Assert.Equal(FrameRect(2, 0), Frame(entity, tick: 10, cue: hurt));
        Assert.Equal(FrameRect(2, 1), Frame(entity, tick: 12, cue: hurt));
    }

    /// <summary>A non-looping death clip clamps on its last frame.</summary>
    [Fact]
    public void Death_clip_holds_its_last_frame()
    {
        ReplicaEntity dead = Entity(
            Direction.Down,
            vitals: new VitalsView(Hp: 0, Mp: 0, MaxHp: 30, MaxMp: 0));

        Assert.Equal(FrameRect(2, 2), Frame(dead, tick: 0));
        Assert.Equal(FrameRect(2, 3), Frame(dead, tick: 4));
        Assert.Equal(FrameRect(2, 3), Frame(dead, tick: 100));
    }

    /// <summary>Walk and run cycles advance with distance, not ticks, so feet keep pace with speed.</summary>
    [Fact]
    public void Walk_and_run_frames_follow_distance_covered()
    {
        ReplicaEntity walking = Entity(Direction.Down, movement: new MovementView(17, MovementPace.Walk, true));
        ReplicaEntity running = Entity(Direction.Down, movement: new MovementView(17, MovementPace.Run, true));

        Assert.Equal(FrameRect(2, 2), Frame(walking, shown: new WorldPosition(0, 0)));
        Assert.Equal(FrameRect(2, 3), Frame(walking, shown: new WorldPosition(512, 0)));
        Assert.Equal(FrameRect(2, 2), Frame(walking, shown: new WorldPosition(1024, 0)));

        Assert.Equal(FrameRect(2, 4), Frame(running, shown: new WorldPosition(0, 0)));
        Assert.Equal(FrameRect(2, 5), Frame(running, shown: new WorldPosition(512, 0)));

        // On the same tick a runner covers more distance and therefore reaches the next step sooner.
        var walkSpeed = 140;
        var runSpeed = 220;
        for (var tick = 0; tick < 5; tick++)
        {
            RectF? walkFrame = Frame(walking, shown: new WorldPosition(walkSpeed * tick, 0));
            RectF? runFrame = Frame(running, shown: new WorldPosition(runSpeed * tick, 0));
            Assert.NotNull(walkFrame);
            Assert.NotNull(runFrame);
            if (tick == 4)
            {
                Assert.Equal(FrameRect(2, 3), walkFrame);
                Assert.Equal(FrameRect(2, 5), runFrame);
            }
        }
    }

    /// <summary>A missing animation falls back to the sheet's idle clip.</summary>
    [Fact]
    public void Missing_animation_falls_back_to_idle()
    {
        var idleOnly = new SpriteSheetDefinition(
            SpriteSheetDirections.Four,
            [new SpriteSheetAnimation("idle", DirectionMajor(Columns, [0, 1]), loop: true)]);
        var asset = new AssetDescriptor(
            SpriteId,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8("idle-only"),
            Columns * FrameWidth,
            Rows * FrameHeight,
            0,
            0,
            0,
            Sheet.Frames,
            idleOnly);
        ReplicaEntity walking = Entity(Direction.Down, movement: new MovementView(17, MovementPace.Walk, true));

        Assert.Equal(CharacterAnimation.Walk, CharacterAnimationSelector.Select(walking, asset));
        RectF? frame = CharacterAnimationPlayer.ResolveFrame(
            walking,
            asset,
            null,
            tick: 0,
            new WorldPosition(0, 0),
            WorldUnitsPerPixel);
        Assert.Equal(FrameRect(2, 0), frame);
    }

    /// <summary>Direction selection maps 1, 4 and 8-direction sheets and picks the nearest row.</summary>
    [Fact]
    public void Direction_selection_uses_facing_or_heading_and_nearest_row()
    {
        ReplicaEntity facingDown = Entity(Direction.Down);
        ReplicaEntity facingLeft = Entity(Direction.Left);
        ReplicaEntity diagonal = Entity(Direction.Up, movement: new MovementView(57, MovementPace.Walk, false));

        Assert.Equal(0, CharacterAnimationPlayer.DirectionIndex(SpriteSheetDirections.One, facingDown));
        Assert.Equal(2, CharacterAnimationPlayer.DirectionIndex(SpriteSheetDirections.Four, facingDown));
        Assert.Equal(3, CharacterAnimationPlayer.DirectionIndex(SpriteSheetDirections.Four, facingLeft));
        Assert.Equal(1, CharacterAnimationPlayer.DirectionIndex(SpriteSheetDirections.Four, diagonal));
        Assert.Equal(4, CharacterAnimationPlayer.DirectionIndex(SpriteSheetDirections.Eight, facingDown));
        Assert.Equal(1, CharacterAnimationPlayer.DirectionIndex(SpriteSheetDirections.Eight, diagonal));
    }

    /// <summary>A direction row selects that direction's frames.</summary>
    [Fact]
    public void Direction_frames_change_with_facing_row()
    {
        Assert.Equal(FrameRect(1, 0), Frame(Entity(Direction.Right), tick: 0));
        Assert.Equal(FrameRect(3, 0), Frame(Entity(Direction.Left), tick: 0));
        Assert.Equal(FrameRect(0, 0), Frame(Entity(Direction.Up), tick: 0));
    }

    /// <summary>A legacy 3x4 sheet without a definition keeps its idle row and nearest direction fallback.</summary>
    [Fact]
    public void Legacy_sheet_falls_back_to_idle_and_nearest_direction()
    {
        var legacy = new AssetDescriptor(
            SpriteId,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8("legacy-sheet"),
            48,
            64,
            0,
            0,
            0,
            [.. Enumerable.Repeat(new AnimationFrame(0, 0, 16, 16, 6), 12)]);
        ReplicaEntity entity = Entity(Direction.Left);

        RectF? frame = CharacterAnimationPlayer.ResolveFrame(
            entity,
            legacy,
            null,
            tick: 17,
            new WorldPosition(0, 0),
            WorldUnitsPerPixel);

        Assert.Equal(new RectF(0, 48, 16, 16), frame);
    }

    /// <summary>Animated map frames advance with the shared tick using authored frame durations.</summary>
    [Fact]
    public void Animated_asset_frames_resolve_from_the_shared_tick()
    {
        var asset = new AssetDescriptor(
            SpriteId,
            AssetKind.Animation,
            ContentHash.FromUtf8("animated-tile"),
            32,
            16,
            0,
            0,
            0,
            [
                new AnimationFrame(0, 0, 16, 16, 4),
                new AnimationFrame(16, 0, 16, 16, 6),
            ]);

        Assert.Equal(new RectF(0, 0, 16, 16), AnimationFrameResolver.Resolve(asset, tick: 0));
        Assert.Equal(new RectF(0, 0, 16, 16), AnimationFrameResolver.Resolve(asset, tick: 3));
        Assert.Equal(new RectF(16, 0, 16, 16), AnimationFrameResolver.Resolve(asset, tick: 4));
        Assert.Equal(new RectF(16, 0, 16, 16), AnimationFrameResolver.Resolve(asset, tick: 9));
        Assert.Equal(new RectF(0, 0, 16, 16), AnimationFrameResolver.Resolve(asset, tick: 10));
    }

    private static RectF? Frame(
        ReplicaEntity entity,
        ulong tick = 0,
        CharacterAnimationCue? cue = null,
        WorldPosition? shown = null) =>
        CharacterAnimationPlayer.ResolveFrame(
            entity,
            Sheet,
            cue,
            tick,
            shown ?? new WorldPosition(0, 0),
            WorldUnitsPerPixel);

    private static RectF FrameRect(int row, int column) =>
        new(column * FrameWidth, row * FrameHeight, FrameWidth, FrameHeight);

    private static ReplicaEntity Entity(
        Direction facing,
        MovementView? movement = null,
        VitalsView? vitals = null)
    {
        var replica = new ReplicaWorld();
        var result = replica.Apply(new ReplicaSnapshot(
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
                    new ReplicaComponentSet(
                        new PositionView(default, WorldPosition.Zero, facing),
                        vitals,
                        new AppearanceView(SpriteId, 0, 0, 0, 0),
                        null,
                        movement)),
            ],
            updates: [],
            despawns: []));
        if (!result.Applied)
        {
            throw new InvalidOperationException("Fixture keyframe was rejected.");
        }

        return replica.Entities.Single();
    }

    private static AssetDescriptor CreateSheet()
    {
        var frames = new List<AnimationFrame>(Columns * Rows);
        for (var row = 0; row < Rows; row++)
        {
            for (var column = 0; column < Columns; column++)
            {
                frames.Add(new AnimationFrame(
                    column * FrameWidth,
                    row * FrameHeight,
                    FrameWidth,
                    FrameHeight,
                    DurationTicks: 4));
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
            ]);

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
            sheet);
    }

    private static System.Collections.Immutable.ImmutableArray<int> DirectionMajor(
        int columns,
        int[] columnsPerDirection)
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
