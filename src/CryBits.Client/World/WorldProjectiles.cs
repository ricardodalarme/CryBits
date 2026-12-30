using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Effects;

namespace CryBits.Client.World;

/// <summary>The shots the replicated casters have in flight.</summary>
internal sealed class WorldProjectiles(WorldView view)
{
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
            // An arrow without a picture is a thin shaft along the way it flies.
            ShotShape.Add(
                overlays,
                sprite,
                x,
                y,
                layer,
                sprite.IsEmpty && weapon is not null ? (shot.VelocityX, shot.VelocityY) : null
            );
        }
    }
}
