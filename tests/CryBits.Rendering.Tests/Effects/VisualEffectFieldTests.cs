using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Effects;

namespace CryBits.Rendering.Tests.Effects;

/// <summary>An effect must look the same wherever it is drawn, and end.</summary>
public sealed class VisualEffectFieldTests
{
    private static readonly VisualAnchors Anchors = VisualAnchors.Standing(new WorldPosition(10_000, 10_000), 1000);

    private static readonly VisualEffectDefinition Burst = new()
    {
        Id = default,
        Name = default,
        Particles =
        [
            new VisualEffectParticles
            {
                Count = 12,
                LifeMs = 500,
                ColorEnd = new LookTint(255, 0, 0, 40),
            },
        ],
    };

    [Fact]
    public void The_same_seed_and_age_draw_the_same_particles()
    {
        var first = Draw(Burst, 7, 200);

        Assert.Equal(12, first.Count);
        Assert.Equal(first, Draw(Burst, 7, 200));
        Assert.NotEqual(first, Draw(Burst, 8, 200));
    }

    [Fact]
    public void Nothing_is_left_after_the_life_of_a_particle()
    {
        Assert.Empty(Draw(Burst, 7, 500));
    }

    [Fact]
    public void A_group_that_keeps_coming_shows_more_particles_later()
    {
        var stream = Burst with
        {
            Particles =
            [
                new VisualEffectParticles
                {
                    Count = 10,
                    EmitMs = 1000,
                    LifeMs = 2000,
                },
            ],
        };

        Assert.True(Draw(stream, 1, 100).Count < Draw(stream, 1, 900).Count);
    }

    [Fact]
    public void Only_a_following_group_moves_with_its_character()
    {
        var moved = VisualAnchors.Standing(new WorldPosition(20_000, 10_000), 1000);
        var still = Draw(Burst, 3, 100);

        Assert.Equal(still, Draw(Burst, 3, 100, moved));
        var following = Burst with { Particles = [Burst.Particles[0] with { Follows = true }] };
        Assert.NotEqual(still, Draw(following, 3, 100, moved));
    }

    [Fact]
    public void The_stage_drops_a_finished_effect_and_never_holds_more_than_its_capacity()
    {
        var stage = new VisualStage();
        for (var index = 0; index < VisualStage.Capacity + 5; index++)
        {
            stage.Start(Burst, (uint)index, EntityKey.Empty, Anchors);
        }

        Assert.Equal(VisualStage.Capacity, stage.Count);

        stage.Advance(Burst.DurationMs / 1000.0, static _ => null);

        Assert.Equal(0, stage.Count);
    }

    [Fact]
    public void A_held_effect_keeps_coming_until_it_is_released()
    {
        var stage = new VisualStage();
        var key = new VisualHoldKey(EntityKey.Empty, Guid.Parse("7e000000-0000-4000-8000-000000000001"));
        for (var frame = 0; frame < 40; frame++)
        {
            Assert.True(stage.Hold(key, Burst, Anchors));
            stage.ReleaseUnheld();
            stage.Advance(0.1, static _ => null);
        }

        Assert.Equal(1, stage.Count);
        Assert.Equal(12, DrawStage(stage).Count);

        stage.ReleaseUnheld();
        stage.Advance(Burst.DurationMs / 1000.0, static _ => null);

        Assert.Equal(0, stage.Count);
    }

    [Fact]
    public void Too_many_held_effects_do_not_push_each_other_out()
    {
        var stage = new VisualStage();
        for (var index = 0; index < VisualStage.Capacity; index++)
        {
            Assert.True(stage.Hold(new VisualHoldKey(EntityKey.Empty, Guid.Empty, index), Burst, Anchors));
        }

        Assert.False(stage.Hold(new VisualHoldKey(EntityKey.Empty, Guid.Empty, -1), Burst, Anchors));
        Assert.True(stage.Hold(new VisualHoldKey(EntityKey.Empty, Guid.Empty, 0), Burst, Anchors));
    }

    [Fact]
    public void Pieces_that_stay_behind_trail_a_flying_effect()
    {
        var builder = new DrawListBuilder();
        var smoke = Burst with
        {
            Particles =
            [
                new VisualEffectParticles
                {
                    Count = 8,
                    EmitMs = 400,
                    Speed = 0,
                    LifeMs = 400,
                },
            ],
        };

        VisualEffectField.Add(
            builder,
            smoke,
            1,
            1000,
            Anchors,
            Anchors,
            64,
            repeat: new VisualRepeat(double.PositiveInfinity, DriftX: 4)
        );

        var xs = Quads(builder).Select(static quad => quad.Destination.X).ToArray();
        Assert.True(xs.Max() <= Anchors.Center.X);
        Assert.True(xs.Min() < Anchors.Center.X - 1000);
    }

    [Fact]
    public void The_trail_of_a_held_effect_follows_it_wherever_it_has_flown()
    {
        var stage = new VisualStage();
        var key = new VisualHoldKey(EntityKey.Empty, Guid.Empty);
        var smoke = Burst with
        {
            Particles =
            [
                new VisualEffectParticles
                {
                    Count = 8,
                    EmitMs = 400,
                    Speed = 0,
                    LifeMs = 200,
                },
            ],
        };
        var far = VisualAnchors.Standing(new WorldPosition(60_000, 10_000), 1000);

        Assert.True(stage.Hold(key, smoke, Anchors, driftX: 4));
        stage.Advance(1, static _ => null);
        Assert.True(stage.Hold(key, smoke, far, driftX: 4));

        Assert.All(DrawStage(stage), quad => Assert.InRange(quad.Destination.X, far.Center.X - 1200, far.Center.X));
    }

    private static List<DrawQuad> DrawStage(VisualStage stage)
    {
        var builder = new DrawListBuilder();
        stage.Draw(builder, 64);
        return Quads(builder);
    }

    private static List<DrawQuad> Quads(DrawListBuilder builder)
    {
        return [.. builder.Build().Items.OfType<DrawQuad>()];
    }

    private static readonly VisualEffectDefinition Glint = new()
    {
        Id = default,
        Name = default,
        LightRadius = 16,
        LightMs = 1,
    };

    [Fact]
    public void Twenty_quick_lights_make_one_steady_glow()
    {
        var stage = new VisualStage();
        var levels = new List<float>();
        for (var frame = 0; frame < 400; frame++)
        {
            // A new light every 100 ms for two seconds, then nothing.
            if (frame % 10 == 0 && frame < 200)
            {
                stage.Start(Glint, (uint)frame, EntityKey.Empty, Anchors);
            }

            stage.Advance(0.01, static _ => null);
            levels.Add(Glow(stage));
        }

        for (var frame = 1; frame < levels.Count; frame++)
        {
            Assert.True(Math.Abs(levels[frame] - levels[frame - 1]) <= 10.0 / 300 + 0.001, $"jump at frame {frame}");
        }

        // Once up it stays up, and it goes down only when the lights stop.
        Assert.All(levels.Skip(30).Take(170), static level => Assert.True(level >= 1f));
        Assert.Equal(0f, levels[^1]);
    }

    [Fact]
    public void A_light_alone_takes_more_than_a_second_to_come_and_go()
    {
        var stage = new VisualStage();
        stage.Start(Glint, 1, EntityKey.Empty, Anchors);
        var lit = 0;
        for (var frame = 0; frame < 200; frame++)
        {
            stage.Advance(0.01, static _ => null);
            lit += Glow(stage) > 0 ? 1 : 0;
        }

        Assert.InRange(lit, 145, 151);
    }

    [Fact]
    public void A_light_does_not_go_out_when_its_effect_makes_room()
    {
        var stage = new VisualStage();
        stage.Start(Glint, 1, EntityKey.Empty, Anchors);
        stage.Advance(0.3, static _ => null);
        for (var index = 0; index < VisualStage.Capacity; index++)
        {
            stage.Start(Burst, (uint)index, EntityKey.Empty, Anchors);
        }

        Assert.True(Glow(stage) >= 1f);
    }

    private static float Glow(VisualStage stage)
    {
        var lights = new List<LightSource>();
        stage.AddLights(lights);
        Assert.All(lights, static light => Assert.True(light.Blends));
        return lights.Count == 0 ? 0 : lights.Max(static light => light.Strength);
    }

    [Fact]
    public void Many_effect_lights_are_no_brighter_than_the_brightest_one()
    {
        var light = new LightSource(1000, 1000, 2000, LightSource.Warm, Flickers: false)
        {
            Blends = true,
            Strength = 0.4f,
        };

        Assert.Equal(Night([light]), Night([.. Enumerable.Repeat(light, 20)]));
        Assert.NotEqual(Night([light]), Night([light with { Strength = 1f }]));
    }

    private static List<DrawCommand> Night(IReadOnlyList<LightSource> lights)
    {
        var builder = new DrawListBuilder();
        new LightField().Add(builder, new WorldBounds(0, 0, 4000, 4000), 256, LightField.Darkness(90), lights, 0);
        return [.. builder.Build().Commands];
    }

    [Fact]
    public void A_full_stage_drops_the_least_important_effect_first()
    {
        var viewer = new EntityKey(Guid.Parse("e27f0000-0000-4000-8000-000000000010"));
        var stage = new VisualStage { Viewer = viewer };
        var high = Burst with
        {
            Priority = VisualEffectPriority.High,
            Particles = [Burst.Particles[0] with { Count = 1 }],
        };
        var low = Burst with { Priority = VisualEffectPriority.Low };
        stage.Start(high, 1, EntityKey.Empty, Anchors);
        for (var index = 1; index < VisualStage.Capacity; index++)
        {
            stage.Start(Burst, (uint)index, viewer, Anchors);
        }

        // Nothing is less important than a low effect of someone else, so it does not get in.
        stage.Start(low, 2, EntityKey.Empty, Anchors);

        var into = new DrawListBuilder();
        stage.Advance(0.1, static _ => null);
        stage.Draw(into, 64);
        Assert.Equal(VisualStage.Capacity, stage.Count);
        Assert.Equal(((VisualStage.Capacity - 1) * 12) + 1, into.Build().Count);

        // The viewer's own takes the place of the other's effect, high as it is.
        stage.Start(Burst, 3, viewer, Anchors);
        into = new DrawListBuilder();
        stage.Advance(0, static _ => null);
        stage.Draw(into, 64);
        Assert.Equal(VisualStage.Capacity * 12, into.Build().Count);
    }

    [Fact]
    public void An_effect_that_cannot_reach_the_screen_is_not_drawn()
    {
        var stage = new VisualStage();
        stage.Start(Burst, 1, EntityKey.Empty, Anchors);
        stage.Advance(0.1, static _ => null);

        var away = new DrawListBuilder();
        stage.Draw(away, 64, view: new RectF(1_000_000, 1_000_000, 10_000, 10_000));
        var near = new DrawListBuilder();
        stage.Draw(near, 64, view: new RectF(9_000, 9_000, 2_000, 2_000));

        Assert.True(away.Build().IsEmpty);
        Assert.False(near.Build().IsEmpty);
        Assert.Equal(1, stage.Count);
    }

    [Fact]
    public void The_reach_of_an_effect_covers_every_particle_it_draws()
    {
        var wild = Burst with
        {
            Particles =
            [
                new VisualEffectParticles
                {
                    Count = 200,
                    LifeMs = 1000,
                    Speed = 300,
                    Gravity = 500,
                    AreaRadius = 20,
                    OffsetX = 30,
                },
            ],
        };
        var reach = VisualEffectField.Reach(wild) * 100;

        for (var age = 0; age < 1000; age += 50)
        {
            foreach (var command in Draw(wild, 5, age))
            {
                var rect = Assert.IsType<DrawQuad>(command).Destination;
                Assert.InRange(rect.X, Anchors.Feet.X - reach - 100, Anchors.Feet.X + reach + 100);
                Assert.InRange(rect.Y, Anchors.Head.Y - reach - 100, Anchors.Feet.Y + reach + 100);
            }
        }
    }

    [Fact]
    public void Glowing_pictures_of_many_effects_are_drawn_together_and_then_their_particles()
    {
        var sheet = new AssetId(Guid.Parse("e27f0000-0000-4000-8000-0000000000a1"));
        var assets = new AssetCatalog([
            new AssetDescriptor(sheet, AssetKind.Texture, ContentHash.From([1]), 96, 16, 0, 0, 0),
        ]);
        var burst = Burst with
        {
            Pictures =
            [
                new VisualEffectPicture
                {
                    Picture = sheet,
                    Columns = 6,
                    GlowsInDark = true,
                },
            ],
            Particles = [Burst.Particles[0] with { GlowsInDark = true }],
        };
        var stage = new VisualStage();
        for (var index = 0; index < 10; index++)
        {
            stage.Start(
                burst,
                (uint)index,
                EntityKey.Empty,
                VisualAnchors.Standing(new WorldPosition(10_000, 10_000 + (index * 1000)), 1000)
            );
        }

        stage.Advance(0.1, static _ => null);
        var builder = new DrawListBuilder();
        stage.Draw(builder, 64, assets);
        var kinds = builder.Build().Commands.Select(static command => command is DrawSprite).ToList();

        // A change of texture ends a batch: one change for all ten, not two for each.
        Assert.Equal(1, kinds.Zip(kinds.Skip(1)).Count(static pair => pair.First != pair.Second));
    }

    [Fact]
    public void A_picture_shows_its_frames_in_order_and_then_goes()
    {
        var sheet = new AssetId(Guid.Parse("e27f0000-0000-4000-8000-0000000000a1"));
        var assets = new AssetCatalog([
            new AssetDescriptor(sheet, AssetKind.Texture, ContentHash.From([1]), 48, 24, 0, 0, 0),
        ]);
        var effect = Burst with
        {
            Particles = [],
            Pictures =
            [
                new VisualEffectPicture
                {
                    Picture = sheet,
                    Columns = 2,
                    Rows = 1,
                    FrameMs = 100,
                    Additive = true,
                },
            ],
        };
        DrawSprite? At(double age)
        {
            var builder = new DrawListBuilder();
            VisualEffectField.Add(builder, effect, 1, age, Anchors, Anchors, 100, assets);
            return builder.Build().Commands.OfType<DrawSprite>().SingleOrDefault();
        }

        Assert.Equal(new RectF(0, 0, 24, 24), At(50)!.Source);
        Assert.Equal(new RectF(24, 0, 24, 24), At(150)!.Source);
        Assert.True(At(150)!.Additive);
        Assert.Null(At(200));
        Assert.Equal(200, effect.DurationMs);
    }

    [Fact]
    public void A_turning_group_flies_the_way_its_character_faces()
    {
        var spray = Burst with
        {
            Particles =
            [
                Burst.Particles[0] with
                {
                    Turns = true,
                    Direction = 0,
                    Spread = 0,
                    Speed = 100,
                    OffsetX = 5,
                    SizeStart = 1,
                },
            ],
        };
        float Side(Direction facing) =>
            Draw(spray, 3, 300, angle: VisualAnchors.AngleOf(facing))
                .Cast<DrawQuad>()
                .Average(static quad => quad.Destination.X) - Anchors.Center.X;

        Assert.True(Side(Direction.Right) > 0);
        Assert.True(Side(Direction.Left) < 0);
        Assert.Equal(Draw(spray, 3, 300), Draw(spray, 3, 300, angle: VisualAnchors.AngleOf(Direction.None)));
    }

    [Fact]
    public void A_turning_picture_turns_and_moves_its_offset_with_the_facing()
    {
        var (effect, assets) = Sheet(new VisualEffectPicture { Turns = true, OffsetX = 10 });
        var down = Anchors with { Angle = 90 };
        var builder = new DrawListBuilder();

        VisualEffectField.Add(builder, effect, 1, 0, down, down, 100, assets);

        var sprite = Assert.Single(builder.Build().Commands.OfType<DrawSprite>());
        Assert.Equal(90, sprite.Rotation);
        Assert.Equal(Anchors.Center.X, sprite.Destination.X + (sprite.Destination.Width / 2), 100f);
        Assert.Equal(Anchors.Center.Y + 1000, sprite.Destination.Y + (sprite.Destination.Height / 2), 100f);
    }

    [Fact]
    public void A_beam_picture_stretches_from_the_one_who_did_it_to_the_target()
    {
        var (effect, assets) = Sheet(new VisualEffectPicture { Anchor = VisualEffectAnchor.Beam });
        var caster = VisualAnchors.Standing(new WorldPosition(Anchors.Feet.X, Anchors.Feet.Y - 4000), 1000);
        var builder = new DrawListBuilder();

        VisualEffectField.Add(
            builder,
            effect,
            1,
            0,
            Anchors,
            Anchors,
            100,
            assets,
            source: new VisualSource(caster, caster)
        );

        var sprite = Assert.Single(builder.Build().Commands.OfType<DrawSprite>());
        Assert.Equal(90, sprite.Rotation);
        Assert.Equal(4000f, sprite.Destination.Width);
        Assert.Equal(Anchors.Center.Y - 2000, sprite.Destination.Y + (sprite.Destination.Height / 2), 1f);
    }

    [Fact]
    public void Beam_particles_lie_between_the_two_and_need_both()
    {
        var chain = Burst with
        {
            Particles =
            [
                Burst.Particles[0] with
                {
                    Anchor = VisualEffectAnchor.Beam,
                    Count = 100,
                    Speed = 0,
                    SizeStart = 1,
                },
            ],
        };
        var caster = VisualAnchors.Standing(new WorldPosition(Anchors.Feet.X - 6000, Anchors.Feet.Y), 1000);
        var builder = new DrawListBuilder();

        VisualEffectField.Add(builder, chain, 4, 0, Anchors, Anchors, 100, source: new VisualSource(caster, caster));

        var along = builder.Build().Commands.Cast<DrawQuad>().Select(static quad => quad.Destination.X).ToList();
        Assert.InRange(along.Min(), caster.Center.X - 100, caster.Center.X + 1000);
        Assert.InRange(along.Max(), Anchors.Center.X - 1000, Anchors.Center.X);
        Assert.Empty(Draw(chain, 4, 0));
    }

    [Fact]
    public void A_beam_whose_two_ends_are_off_screen_still_crosses_it()
    {
        var chain = Burst with { Particles = [Burst.Particles[0] with { Anchor = VisualEffectAnchor.Beam }] };
        var stage = new VisualStage();
        var from = VisualAnchors.Standing(new WorldPosition(0, 10_000), 1000);
        var to = VisualAnchors.Standing(new WorldPosition(100_000, 10_000), 1000);
        stage.Start(chain, 1, EntityKey.Empty, to, default, from);
        stage.Advance(0.05, static _ => null);
        var builder = new DrawListBuilder();

        stage.Draw(builder, 100, null, new RectF(40_000, 8_000, 20_000, 4_000));

        Assert.NotEqual(0, builder.Count);
    }

    private static (VisualEffectDefinition Effect, AssetCatalog Assets) Sheet(VisualEffectPicture picture)
    {
        var sheet = new AssetId(Guid.Parse("e27f0000-0000-4000-8000-0000000000a1"));
        var assets = new AssetCatalog([
            new AssetDescriptor(sheet, AssetKind.Texture, ContentHash.From([1]), 16, 16, 0, 0, 0),
        ]);
        return (Burst with { Particles = [], Pictures = [picture with { Picture = sheet }] }, assets);
    }

    [Fact]
    public void What_the_viewer_does_to_another_is_not_thinned()
    {
        var viewer = new EntityKey(Guid.Parse("e27f0000-0000-4000-8000-000000000021"));
        var ally = new EntityKey(Guid.Parse("e27f0000-0000-4000-8000-000000000022"));
        int Drawn(EntityKey source)
        {
            var stage = new VisualStage { Viewer = viewer, LessEffects = true };
            stage.Start(Burst, 1, ally, Anchors, source, Anchors);
            stage.Advance(0.1, static _ => null);
            var builder = new DrawListBuilder();
            stage.Draw(builder, 100);
            return builder.Count;
        }

        Assert.Equal(12, Drawn(viewer));
        Assert.Equal(4, Drawn(default));
    }

    [Fact]
    public void A_character_that_jumps_elsewhere_leaves_its_effect_behind()
    {
        var subject = new EntityKey(Guid.Parse("e27f0000-0000-4000-8000-000000000023"));
        var effect = Burst with { Particles = [Burst.Particles[0] with { Follows = true }] };
        List<DrawCommand> After(WorldPosition moved)
        {
            var stage = new VisualStage();
            stage.Start(effect, 1, subject, Anchors);
            stage.Advance(0.02, _ => VisualAnchors.Standing(moved, 1000));
            var builder = new DrawListBuilder();
            stage.Draw(builder, 100);
            return [.. builder.Build().Commands];
        }

        var still = After(Anchors.Feet);
        Assert.NotEqual(still, After(new WorldPosition(Anchors.Feet.X + 500, Anchors.Feet.Y)));
        Assert.Equal(still, After(new WorldPosition(Anchors.Feet.X + 20_000, Anchors.Feet.Y)));
    }

    [Fact]
    public void The_scatter_of_a_cue_is_the_same_in_every_process()
    {
        Assert.Equal(200685147u, VisualStage.SeedFor(new WorldPosition(19_456, 16_384), 1234));
    }

    [Fact]
    public void A_lasting_effect_that_makes_room_takes_its_light_with_it()
    {
        var lit = Burst with { LightRadius = 2, Priority = VisualEffectPriority.Low };
        var stage = new VisualStage();
        Assert.True(stage.Hold(new VisualHoldKey(EntityKey.Empty, Guid.Empty, 1), lit, Anchors));
        for (var index = 0; index < VisualStage.Capacity; index++)
        {
            stage.Start(Burst, (uint)index, EntityKey.Empty, Anchors);
        }

        stage.ReleaseUnheld();
        stage.ReleaseUnheld();
        stage.Advance(10, static _ => null);
        var lights = new List<LightSource>();
        stage.AddLights(lights);

        Assert.Empty(lights);
    }

    [Fact]
    public void Many_large_effects_stay_within_the_particle_budget()
    {
        var large = Burst with { Particles = [Burst.Particles[0] with { Count = VisualEffectParticles.MaxCount }] };
        var stage = new VisualStage();
        for (var index = 0; index < 40; index++)
        {
            stage.Start(large, (uint)index, EntityKey.Empty, Anchors);
        }

        stage.Advance(0.1, static _ => null);
        var builder = new DrawListBuilder();
        stage.Draw(builder, 100);

        Assert.Equal(VisualStage.ParticleBudget, builder.Build().Count);
    }

    [Fact]
    public void Only_the_viewers_effects_shake_and_flash_the_screen()
    {
        var viewer = new EntityKey(Guid.Parse("e27f0000-0000-4000-8000-000000000011"));
        var blow = Burst with { ShakePixels = 4, FlashOpacity = 40 };
        var other = new VisualStage { Viewer = viewer };
        other.Start(blow, 1, EntityKey.Empty, Anchors);

        Assert.Null(other.Flash());
        Assert.Equal((0, 0), other.Shake(100));

        var own = new VisualStage { Viewer = viewer };
        own.Start(blow, 1, viewer, Anchors);

        Assert.Equal(102, own.Flash()!.Value.A);
        var (x, y) = own.Shake(100);
        Assert.True(Math.Abs(x) <= 400 && Math.Abs(y) <= 400 && (x, y) != (0, 0));
        own.Shakes = false;
        Assert.Equal((0, 0), own.Shake(100));
    }

    [Fact]
    public void Flashes_never_start_closer_than_the_gate_allows()
    {
        var viewer = new EntityKey(Guid.Parse("e27f0000-0000-4000-8000-000000000012"));
        var blow = Burst with { FlashOpacity = 40 };
        var stage = new VisualStage { Viewer = viewer };
        var started = new List<double>();
        var lit = false;
        for (var time = 0.0; time < 600; time += 0.1)
        {
            stage.Gate.Advance(0.1);
            stage.Advance(0.1, static _ => null);
            stage.Start(blow, 1, viewer, Anchors);
            var now = stage.Flash() is not null;
            if (now && !lit)
            {
                started.Add(time);
            }

            lit = now;
        }

        Assert.NotEmpty(started);
        Assert.All(started.Zip(started.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 1.1));
    }

    [Fact]
    public void Reduced_flashing_is_a_faint_tint_that_does_not_pulse()
    {
        var viewer = new EntityKey(Guid.Parse("e27f0000-0000-4000-8000-000000000013"));
        var stage = new VisualStage { Viewer = viewer, ReduceFlashing = true };
        stage.Start(Burst with { FlashOpacity = 60, FlashMs = 400 }, 1, viewer, Anchors);

        var first = stage.Flash()!.Value;
        stage.Advance(0.2, static _ => null);

        Assert.True(first.A <= 21);
        Assert.Equal(first, stage.Flash());
    }

    private static List<DrawCommand> Draw(
        VisualEffectDefinition effect,
        uint seed,
        double age,
        VisualAnchors? now = null,
        int angle = 0
    )
    {
        var builder = new DrawListBuilder();
        VisualEffectField.Add(builder, effect, seed, age, Anchors with { Angle = angle }, now ?? Anchors, 100);
        return [.. builder.Build().Commands];
    }
}
