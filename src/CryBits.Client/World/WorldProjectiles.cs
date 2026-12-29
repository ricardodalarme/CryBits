using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Client.World;

/// <summary>The shots the replicated casters have in flight.</summary>
internal sealed class WorldProjectiles(WorldView view)
{
    private const int ProjectileSize = 512;
    private const int ShaftWidth = 96;

    public void Add(DrawListBuilder overlays)
    {
        foreach (var flying in view.Effects.Lasting.Shots)
        {
            var shot = flying.Shot;
            var weapon = view.Effects.Lasting.Weapon(shot);
            var sprite = view.Content.Definitions.Spells.TryGet(
                new ContentId<SpellDefinition>(shot.Source),
                out var spell
            )
                ? spell.ProjectileSprite
                : weapon?.ProjectileSprite ?? default;

            // A shot with an effect and no picture is the effect alone.
            if (
                sprite.IsEmpty
                && view.Effects.Lasting.ShotVisual(shot) is { } trail
                && view.Content.Definitions.VisualEffects.TryGet(trail, out _)
            )
            {
                continue;
            }

            var (x, y) = (flying.At.X, flying.At.Y);
            var layer = shot.Floor != 0 ? SceneLayers.RaisedCharacters : SceneLayers.Characters;
            var area = new RectF(x - (ProjectileSize / 2), y - (ProjectileSize / 2), ProjectileSize, ProjectileSize);
            if (sprite.IsEmpty && weapon is not null)
            {
                // An arrow without a picture is a thin shaft along the way it flies.
                var across = Math.Abs(shot.VelocityX) >= Math.Abs(shot.VelocityY);
                var (width, height) = across ? (ProjectileSize, ShaftWidth) : (ShaftWidth, ProjectileSize);
                var shaft = new RectF(x - (width / 2), y - (height / 2), width, height);
                overlays.Add(new DrawQuad(shaft, new Rgba(235, 220, 180, 255), layer, y));
            }
            else if (sprite.IsEmpty)
            {
                overlays.Add(new DrawQuad(area, new Rgba(255, 200, 80, 255), layer, y));
            }
            else
            {
                overlays.Add(new DrawSprite(sprite, area, null, layer, y, Rgba.White, SpriteFlip.None));
            }
        }
    }
}
