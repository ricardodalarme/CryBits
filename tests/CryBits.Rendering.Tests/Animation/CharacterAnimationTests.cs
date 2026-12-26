using CryBits.Contracts.Common;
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

    /// <summary>A sheet that does not draw being hit goes on with what it was doing.</summary>
    [Fact]
    public void A_hit_reaction_a_sheet_cannot_show_does_not_cancel_the_attack()
    {
        var noHurt = new AssetDescriptor(
            Sheet.Id, Sheet.Kind, Sheet.ContentHash, Sheet.Width, Sheet.Height, 0, 0, 0, Sheet.Frames,
            new SpriteSheetDefinition(
                Sheet.SpriteSheet!.Directions,
                [.. Sheet.SpriteSheet.Animations.Where(clip => clip.Name != "hurt")]));
        ReplicaEntity standing = Entity(Direction.Down);
        ReplicaEntity walking = Entity(Direction.Down, movement: new MovementView(17, MovementPace.Walk, true));
        var hitMidSwing = new CharacterAnimationCue(CharacterAnimation.Hurt, 11, AttackStartTick: 10);

        Assert.Equal(CharacterAnimation.Attack, CharacterAnimationSelector.Select(standing, noHurt, hitMidSwing, 11));
        Assert.Equal(CharacterAnimation.Hurt, CharacterAnimationSelector.Select(standing, Sheet, hitMidSwing, 11));
        Assert.Equal(
            CharacterAnimation.Walk,
            CharacterAnimationSelector.Select(walking, noHurt, new CharacterAnimationCue(CharacterAnimation.Hurt, 11), 11));
    }

    /// <summary>VitalPools below zero health select the death clip over movement.</summary>
    [Fact]
    public void Select_prefers_death_when_health_is_gone()
    {
        ReplicaEntity dead = Entity(
            Direction.Down,
            movement: new MovementView(17, MovementPace.Run, true),
            vitals: new CryBits.Gameplay.Shared.Vitals.VitalPools(Hp: 0, Mp: 0, MaxHp: 30, MaxMp: 0));
        ReplicaEntity alive = Entity(
            Direction.Down,
            vitals: new CryBits.Gameplay.Shared.Vitals.VitalPools(Hp: 1, Mp: 0, MaxHp: 30, MaxMp: 0));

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

    /// <summary>An animation that plays once goes on with its next one, which stays until the player walks.</summary>
    [Fact]
    public void An_ended_animation_goes_on_with_its_next_one()
    {
        AssetDescriptor sheet = WithOwn(
            new SpriteSheetAnimation("attack", DirectionMajor(Columns, [6, 7]), loop: false, frameTicks: 2, next: "ready"),
            new SpriteSheetAnimation("ready", DirectionMajor(Columns, [8]), loop: true));
        ReplicaEntity standing = Entity(Direction.Down);
        var cue = new CharacterAnimationCue(CharacterAnimation.Attack, 10);

        Assert.Equal("attack", Playing(standing, sheet, cue, 13));
        Assert.Equal("ready", Playing(standing, sheet, cue, 14));
        Assert.Equal("ready", Playing(standing, sheet, cue, 400));
        Assert.Equal("idle", Playing(standing, sheet, cue with { Moved = true }, 400));
    }

    /// <summary>A player's own animation shows while standing, under attacks, and not while walking.</summary>
    [Fact]
    public void An_own_animation_shows_while_standing()
    {
        AssetDescriptor sheet = WithOwn(
            new SpriteSheetAnimation("sit", DirectionMajor(Columns, [8, 9]), loop: false, frameTicks: 2, next: "sitting"),
            new SpriteSheetAnimation("sitting", DirectionMajor(Columns, [9]), loop: true));
        ReplicaEntity standing = Entity(Direction.Down);
        ReplicaEntity walking = Entity(Direction.Down, movement: new MovementView(17, MovementPace.Walk, true));
        var sit = new CharacterAnimationCue(CharacterAnimation.Idle, 0) { Emote = "sit", EmoteStartTick = 10 };

        Assert.Equal("sit", Playing(standing, sheet, sit, 11));
        Assert.Equal("sitting", Playing(standing, sheet, sit, 100));
        Assert.Equal("walk", Playing(walking, sheet, sit, 100));
        Assert.Equal("attack", Playing(standing, sheet, sit with { Animation = CharacterAnimation.Attack, StartTick = 100 }, 101));
    }

    /// <summary>The blow lands where the maker marked it, and a marked step is reached once a cycle.</summary>
    [Fact]
    public void A_marked_hit_delays_until_its_step()
    {
        AssetDescriptor sheet = WithOwn(new SpriteSheetAnimation(
            "attack", DirectionMajor(Columns, [6, 7, 8]), loop: false, frameTicks: 5,
            marks: [new AnimationMark(2, AnimationMarkKind.Hit)]));

        Assert.Equal(10, AnimationMarks.HitDelayTicks(sheet, 2));
        Assert.Equal(0, AnimationMarks.HitDelayTicks(Sheet, 2));
        Assert.True(AnimationMarks.Reached(2, 1, 2));
        Assert.True(AnimationMarks.Reached(2, 1, 0));
        Assert.True(AnimationMarks.Reached(0, -1, 0));
        Assert.False(AnimationMarks.Reached(2, 2, 2));
        Assert.False(AnimationMarks.Reached(2, 0, 1));
    }

    private static string Playing(ReplicaEntity entity, AssetDescriptor sheet, CharacterAnimationCue cue, ulong tick) =>
        CharacterAnimationSelector.Playing(entity, sheet, cue, tick)!.Value.Clip.Name;

    private static AssetDescriptor WithOwn(params SpriteSheetAnimation[] own) => new(
        Sheet.Id, Sheet.Kind, Sheet.ContentHash, Sheet.Width, Sheet.Height, 0, 0, 0, Sheet.Frames,
        new SpriteSheetDefinition(
            Sheet.SpriteSheet!.Directions,
            [.. Sheet.SpriteSheet.Animations.Where(clip => own.All(mine => mine.Name != clip.Name)), .. own]));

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
            vitals: new CryBits.Gameplay.Shared.Vitals.VitalPools(Hp: 0, Mp: 0, MaxHp: 30, MaxMp: 0));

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

    /// <summary>Eight-direction headings round to the nearest 45-degree row, not the one below.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    [InlineData(6, 3)]
    [InlineData(12, 3)]
    [InlineData(13, 4)]
    [InlineData(16, 4)]
    [InlineData(20, 4)]
    [InlineData(21, 5)]
    [InlineData(28, 5)]
    [InlineData(29, 6)]
    [InlineData(33, 6)]
    [InlineData(36, 6)]
    [InlineData(37, 7)]
    [InlineData(44, 7)]
    [InlineData(45, 0)]
    [InlineData(49, 0)]
    [InlineData(52, 0)]
    [InlineData(53, 1)]
    [InlineData(60, 1)]
    [InlineData(61, 2)]
    [InlineData(64, 2)]
    public void Eight_direction_heading_rounds_to_nearest_sector(byte heading, int expected)
    {
        ReplicaEntity entity = Entity(
            Direction.Down,
            movement: new MovementView(heading, MovementPace.Walk, false));

        Assert.Equal(expected, CharacterAnimationPlayer.DirectionIndex(SpriteSheetDirections.Eight, entity));
    }

    /// <summary>Four-direction headings keep rounding to the nearest cardinal row.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(6, 1)]
    [InlineData(8, 1)]
    [InlineData(9, 2)]
    [InlineData(16, 2)]
    [InlineData(17, 2)]
    [InlineData(24, 2)]
    [InlineData(25, 3)]
    [InlineData(33, 3)]
    [InlineData(41, 0)]
    [InlineData(49, 0)]
    [InlineData(57, 1)]
    [InlineData(64, 1)]
    public void Four_direction_heading_rounds_to_nearest_cardinal(byte heading, int expected)
    {
        ReplicaEntity entity = Entity(
            Direction.Up,
            movement: new MovementView(heading, MovementPace.Walk, false));

        Assert.Equal(expected, CharacterAnimationPlayer.DirectionIndex(SpriteSheetDirections.Four, entity));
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


    /// <summary>Diagonal walks advance with distance instead of a frozen coordinate sum.</summary>
    [Theory]
    [InlineData(45, -45, 57, 1)]
    [InlineData(-45, 45, 25, 3)]
    public void Diagonal_walk_phase_advances_with_travelled_distance(int deltaX, int deltaY, byte heading, int row)
    {
        ReplicaWorld replica = MovingReplica(
            Direction.Down,
            new MovementView(heading, MovementPace.Walk, true),
            WorldPosition.Zero);

        for (var tick = 0; tick <= 9; tick++)
        {
            var shown = new WorldPosition(deltaX * tick, deltaY * tick);
            if (tick > 0)
            {
                Advance(replica, shown, (ulong)(tick + 1));
            }

            ReplicaEntity entity = replica.Entities.Single();
            RectF? frame = CharacterAnimationPlayer.ResolveFrame(
                entity,
                Sheet,
                null,
                tick: 0,
                shown,
                WorldUnitsPerPixel);

            // Each diagonal step covers floor(sqrt(45^2 + 45^2)) = 63 world units.
            int expected = (int)(((long)tick * 63 / 512) % 2);
            Assert.Equal(FrameRect(row, 2 + expected), frame);
        }
    }

    /// <summary>Moving left or up from positive coordinates advances the walk forward.</summary>
    [Theory]
    [InlineData(-64, 0, 33, 3)]
    [InlineData(0, -64, 49, 0)]
    public void Reverse_axis_walk_phase_advances_with_travelled_distance(
        int deltaX,
        int deltaY,
        byte heading,
        int row)
    {
        var start = new WorldPosition(deltaX == 0 ? 0 : 512, deltaY == 0 ? 0 : 512);
        ReplicaWorld replica = MovingReplica(
            Direction.Down,
            new MovementView(heading, MovementPace.Walk, true),
            start);

        for (var tick = 0; tick <= 8; tick++)
        {
            var shown = new WorldPosition(start.X + (deltaX * tick), start.Y + (deltaY * tick));
            if (tick > 0)
            {
                Advance(replica, shown, (ulong)(tick + 1));
            }

            ReplicaEntity entity = replica.Entities.Single();
            RectF? frame = CharacterAnimationPlayer.ResolveFrame(
                entity,
                Sheet,
                null,
                tick: 0,
                shown,
                WorldUnitsPerPixel);

            int expected = tick == 8 ? 1 : 0;
            Assert.Equal(FrameRect(row, 2 + expected), frame);
        }
    }

    /// <summary>Turning around keeps adding distance instead of rewinding the frame phase.</summary>
    [Fact]
    public void Walk_phase_tracks_the_path_through_a_turnaround()
    {
        ReplicaWorld replica = MovingReplica(
            Direction.Right,
            new MovementView(1, MovementPace.Walk, true),
            WorldPosition.Zero);

        for (var tick = 1; tick <= 16; tick++)
        {
            int x = tick <= 8 ? tick * 64 : (16 - tick) * 64;
            var shown = new WorldPosition(x, 0);
            Advance(replica, shown, (ulong)(tick + 1));

            ReplicaEntity entity = replica.Entities.Single();
            RectF? frame = CharacterAnimationPlayer.ResolveFrame(
                entity,
                Sheet,
                null,
                tick: 0,
                shown,
                WorldUnitsPerPixel);

            int expected = tick switch
            {
                8 => 1,
                12 => 1,
                16 => 0,
                _ => (tick / 8) % 2,
            };
            Assert.Equal(FrameRect(1, 2 + expected), frame);
        }
    }

    /// <summary>The legacy two-step cycle also advances by travelled distance in every direction.</summary>
    [Theory]
    [InlineData(45, -45, 57, 1)]
    [InlineData(-64, 0, 33, 3)]
    public void Legacy_sheet_phase_follows_travelled_distance(int deltaX, int deltaY, byte heading, int row)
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
        var movement = new MovementView(heading, MovementPace.Walk, true);
        var start = deltaX < 0 ? new WorldPosition(512, 0) : WorldPosition.Zero;
        ReplicaWorld replica = MovingReplica(Direction.Left, movement, start);
        var shown = new WorldPosition(start.X, start.Y);
        for (var tick = 1; tick <= 9; tick++)
        {
            shown = new WorldPosition(start.X + (deltaX * tick), start.Y + (deltaY * tick));
            Advance(replica, shown, (ulong)(tick + 1));
        }

        RectF? frame = CharacterAnimationPlayer.ResolveFrame(
            replica.Entities.Single(),
            legacy,
            null,
            tick: 0,
            shown,
            WorldUnitsPerPixel);

        // Nine diagonal ticks cover 567 units; eight left ticks cover 512 units: both reach step two.
        Assert.Equal(new RectF(32, row * FrameHeight, FrameWidth, FrameHeight), frame);
    }

    /// <summary>Replacing the newest sample on the same tick keeps travel distance consistent.</summary>
    [Fact]
    public void Same_tick_replacement_keeps_travel_distance_consistent()
    {
        ReplicaWorld replica = MovingReplica(
            Direction.Right,
            new MovementView(1, MovementPace.Walk, true),
            WorldPosition.Zero);
        Advance(replica, new WorldPosition(64, 0), serverTick: 2, sequence: 2);
        Advance(replica, new WorldPosition(1000, 0), serverTick: 2, sequence: 3);

        ReplicaEntity entity = replica.Entities.Single();

        Assert.Equal(FrameRect(1, 2), Frame(entity, shown: new WorldPosition(100, 0)));
        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(700, 0)));
    }

    /// <summary>A regressing snapshot that replaces the newest sample swaps that segment's distance.</summary>
    [Fact]
    public void Regressing_tick_replacement_keeps_travel_distance_consistent()
    {
        ReplicaWorld replica = MovingReplica(
            Direction.Right,
            new MovementView(1, MovementPace.Walk, true),
            WorldPosition.Zero);
        Advance(replica, new WorldPosition(640, 0), serverTick: 5, sequence: 2);
        Advance(replica, new WorldPosition(1280, 0), serverTick: 3, sequence: 3);

        ReplicaEntity entity = replica.Entities.Single();

        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(640, 0)));
        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(960, 0)));
    }

    /// <summary>A shown position resolves on the retained segment that contains it.</summary>
    [Fact]
    public void Travel_distance_uses_the_retained_segment_containing_the_shown_position()
    {
        ReplicaWorld replica = MovingReplica(
            Direction.Right,
            new MovementView(1, MovementPace.Walk, true),
            WorldPosition.Zero);
        Advance(replica, new WorldPosition(640, 0), serverTick: 2);
        Advance(replica, new WorldPosition(1280, 0), serverTick: 3);

        ReplicaEntity entity = replica.Entities.Single();

        // Between the two oldest retained samples: 320 units walked, not 960.
        Assert.Equal(FrameRect(1, 2), Frame(entity, shown: new WorldPosition(320, 0)));
        // Between the two newest retained samples: 960 units walked.
        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(960, 0)));
    }

    /// <summary>A zero-length segment and a shown position before it stay non-negative.</summary>
    [Fact]
    public void Travel_distance_handles_non_positive_segments_and_earlier_positions()
    {
        ReplicaWorld replica = MovingReplica(
            Direction.Right,
            new MovementView(1, MovementPace.Walk, true),
            WorldPosition.Zero);
        Advance(replica, new WorldPosition(0, 0), serverTick: 2);

        ReplicaEntity entity = replica.Entities.Single();

        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(640, 0)));
        Assert.Equal(FrameRect(1, 2), Frame(entity, shown: new WorldPosition(64, 0)));
        Assert.Equal(FrameRect(1, 3), Frame(entity, shown: new WorldPosition(-640, 0)));
    }

    private static ReplicaWorld MovingReplica(
        Direction facing,
        MovementView movement,
        WorldPosition start)
    {
        var replica = new ReplicaWorld();
        ReplicaApplyResult result = replica.Apply(new ReplicaSnapshot(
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
                        new PositionView(default, start, facing),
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

        return replica;
    }

    private static void Advance(
        ReplicaWorld replica,
        WorldPosition position,
        ulong serverTick,
        uint? sequence = null)
    {
        ReplicaApplyResult result = replica.Apply(new ReplicaSnapshot(
            serverTick,
            snapshotSequence: sequence ?? (uint)serverTick,
            baselineSequence: 1,
            ackInputSequence: 0,
            keyframe: false,
            spawns: [],
            updates: [new ReplicaUpdate(
                new WireEntityId(1),
                new ReplicaComponentSet(
                    new PositionView(default, position, Direction.None),
                    null,
                    null))],
            despawns: []));
        if (!result.Applied)
        {
            throw new InvalidOperationException("Fixture update was rejected.");
        }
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
        CryBits.Gameplay.Shared.Vitals.VitalPools? vitals = null)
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
                        new AppearanceView(SpriteId, 0, 0, 0, 0),
                        null,
                        movement)
                    {
                        Components = vitals is { } pools ? [pools] : [],
                    }),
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
