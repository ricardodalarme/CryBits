using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Effects;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Effects;

namespace CryBits.Editor.Panels.Previews;

/// <summary>When the parts of one cast happen, in seconds.</summary>
/// <param name="Cast">When the spell goes off.</param>
/// <param name="Flight">How long the shot flies; 0 when it hits at once.</param>
/// <param name="Length">One whole play, with a pause.</param>
/// <param name="Tiles">How far away the other character stands.</param>
internal sealed record SpellTimes(double Cast, double Flight, double Length, int Tiles)
{
    /// <summary>The moment the spell reaches its target.</summary>
    public double Impact => Cast + Flight;
}

/// <summary>
/// One cast of a spell between two characters: the effects and the shot, drawn by the code the game draws them
/// with. The same spell and moment always give the same picture.
/// </summary>
internal static class SpellScene
{
    private const double Step = 1d / 60;
    private const int Zoom = 2;
    private const int FarthestShown = 4;

    private static readonly EntityKey Caster = new(new Guid("e27f0000-0000-4000-8000-0000000c0011"));
    private static readonly EntityKey Other = new(new Guid("e27f0000-0000-4000-8000-0000000c0012"));

    public static SpellTimes Times(SpellDefinition spell, ContentSnapshot content)
    {
        var tiles = spell.Target == SpellTarget.Self ? 0 : Math.Clamp(spell.RangeTiles, 1, FarthestShown);
        var cast = Math.Min(spell.CastTicks, 10 * TickRate.DefaultHertz) / (double)TickRate.DefaultHertz;
        var flight =
            spell.ProjectileSpeed > 0 && tiles > 0
                ? tiles * WorldUnits.PerTile / (spell.ProjectileSpeed * (double)TickRate.DefaultHertz)
                : 0;
        var after = new[] { spell.CastVisual, spell.ImpactVisual }
            .Select(id => Visual(content, id)?.DurationMs / 1000d ?? 0)
            .Append(0.5)
            .Max();
        return new SpellTimes(cast, flight, cast + flight + after + 0.6, tiles);
    }

    public static (DrawList List, CameraView Camera) Build(
        ContentSnapshot content,
        SpellDefinition spell,
        double seconds,
        int width,
        int height
    )
    {
        var times = Times(spell, content);
        var now = seconds % times.Length;
        var tile = WorldUnits.PerTile;
        var pixel = Math.Max(1, tile / Math.Max(1, content.Rules.TileSize));
        var from = new WorldPosition(0, 0);
        var to = new WorldPosition(times.Tiles * tile, 0);

        var hero = content.Definitions.Classes.Items.FirstOrDefault();
        var casterSheet = PreviewStage.Sheet(content, hero?.Sprite);
        var otherSheet = content
            .Definitions.Npcs.Items.Select(npc => PreviewStage.Sheet(content, npc.Sprite))
            .FirstOrDefault(static sheet => sheet is not null)
            ?? casterSheet;
        var casterAt = PreviewStage.Anchors(from, casterSheet, pixel, Direction.Right);
        var otherAt = PreviewStage.Anchors(to, otherSheet, pixel, Direction.Left);
        var (target, targetAt) = times.Tiles == 0 ? (Caster, casterAt) : (Other, otherAt);
        VisualAnchors? Locate(EntityKey key) =>
            key == Caster ? casterAt
            : key == Other ? otherAt
            : null;

        // A preview that loops never flashes or shakes the screen.
        var stage = new VisualStage
        {
            Viewer = default,
            ReduceFlashing = true,
            Gate = new FlashGate(),
        };
        var casting = Visual(content, spell.CastingVisual);
        var trail = Visual(content, spell.ProjectileVisual);
        var shot = times.Flight > 0;
        VisualAnchors Flying(double at)
        {
            var share = Math.Clamp((at - times.Cast) / times.Flight, 0, 1);
            var point = new WorldPosition(
                casterAt.Center.X + (int)((otherAt.Center.X - casterAt.Center.X) * share),
                casterAt.Center.Y + (int)((otherAt.Center.Y - casterAt.Center.Y) * share)
            );
            return new VisualAnchors(point, point, point) { Angle = VisualAnchors.AngleOf(Direction.Right) };
        }

        var cast = false;
        var hit = false;
        for (var age = 0d; ; age += Step)
        {
            if (!cast && age >= times.Cast)
            {
                cast = true;
                Start(stage, Visual(content, spell.CastVisual), Caster, casterAt, casterAt);
            }

            if (!hit && age >= times.Impact)
            {
                hit = true;
                Start(stage, Visual(content, spell.ImpactVisual), target, targetAt, casterAt);
            }

            if (casting is not null && age < times.Cast)
            {
                stage.Hold(new VisualHoldKey(Caster, casting.Id.Value), casting, casterAt);
            }

            if (trail is not null && shot && age >= times.Cast && age < times.Impact)
            {
                var drift = (otherAt.Center.X - casterAt.Center.X) / (times.Flight * 1000);
                stage.Hold(new VisualHoldKey(Caster, trail.Id.Value, -1), trail, Flying(age), drift, 0);
            }

            stage.ReleaseUnheld();
            var step = Math.Min(Step, now - age);
            if (step <= 0)
            {
                break;
            }

            stage.Advance(step, Locate);
        }

        var camera = new CameraView(
            ((from.X + to.X) / 2) - (width * pixel / Zoom / 2),
            -(tile / 2) - (height * pixel / Zoom / 2),
            Zoom,
            pixel,
            width,
            height
        );
        var view = camera.VisibleWorld;
        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(camera));
        PreviewStage.AddGround(builder, view, EffectBackground.Day);
        var clock = (ulong)(now * TickRate.DefaultHertz);
        PreviewStage.AddCharacter(builder, content, hero, casterSheet, from, Direction.Right, clock, pixel, default, 0);
        if (times.Tiles > 0)
        {
            PreviewStage.AddCharacter(builder, content, null, otherSheet, to, Direction.Left, clock, pixel, default, 0);
        }

        // As in the game, a shot with an effect and no picture is the effect alone.
        if (shot && now >= times.Cast && now < times.Impact && (!spell.ProjectileSprite.IsEmpty || trail is null))
        {
            var at = Flying(now).Center;
            ShotShape.Add(builder, spell.ProjectileSprite, at.X, at.Y, SceneLayers.Characters);
        }

        stage.Draw(builder, pixel, content.Assets, new RectF(view.X, view.Y, view.Width, view.Height));
        return (builder.Build(), camera);
    }

    private static void Start(
        VisualStage stage,
        VisualEffectDefinition? effect,
        EntityKey on,
        VisualAnchors at,
        VisualAnchors from
    )
    {
        if (effect is not null)
        {
            stage.Start(effect, VisualStage.SeedFor(at.Feet, 1), on, at, Caster, from);
        }
    }

    private static VisualEffectDefinition? Visual(ContentSnapshot content, ContentId<VisualEffectDefinition>? id) =>
        id is { } wanted && content.Definitions.VisualEffects.TryGet(wanted, out var effect) ? effect : null;
}
