using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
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
        Particles = [new VisualEffectParticles { Count = 12, LifeMs = 500, ColorEnd = new LookTint(255, 0, 0, 40) }],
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
            Particles = [new VisualEffectParticles { Count = 10, EmitMs = 1000, LifeMs = 2000 }],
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
    public void A_picture_shows_its_frames_in_order_and_then_goes()
    {
        var sheet = new AssetId(Guid.Parse("e27f0000-0000-4000-8000-0000000000a1"));
        var assets = new AssetCatalog([new AssetDescriptor(sheet, AssetKind.Texture, ContentHash.From([1]), 48, 24, 0, 0, 0)]);
        var effect = Burst with
        {
            Particles = [],
            Pictures = [new VisualEffectPicture { Picture = sheet, Columns = 2, Rows = 1, FrameMs = 100, Additive = true }],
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
    public void The_scatter_of_a_cue_is_the_same_in_every_process()
    {
        Assert.Equal(200685147u, VisualStage.SeedFor(new WorldPosition(19_456, 16_384), 1234));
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

    private static List<DrawCommand> Draw(VisualEffectDefinition effect, uint seed, double age, VisualAnchors? now = null)
    {
        var builder = new DrawListBuilder();
        VisualEffectField.Add(builder, effect, seed, age, Anchors, now ?? Anchors, 100);
        return [.. builder.Build().Commands];
    }
}
