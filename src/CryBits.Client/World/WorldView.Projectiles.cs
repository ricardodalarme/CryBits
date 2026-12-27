using CryBits.Core.Ids;
using CryBits.Content.Definitions;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

// The projectiles the replicated casters have in flight.
internal sealed partial class WorldView
{
    private const int ProjectileSize = 512;
    private const int ShaftWidth = 96;

    private void AddProjectiles(DrawListBuilder overlays)
    {
        foreach (ShownShot flying in _lasting.Shots)
        {
            var shot = flying.Shot;
            var weapon = _lasting.Weapon(shot);
            var sprite = _content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(shot.Source), out SpellDefinition? spell)
                ? spell.ProjectileSprite
                : weapon?.ProjectileSprite ?? default;

            // A shot with an effect and no picture is the effect alone.
            if (sprite.IsEmpty && _lasting.ShotVisual(shot) is { } trail
                && _content.Definitions.VisualEffects.TryGet(trail, out _))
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
