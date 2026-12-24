using CryBits.Content.Definitions;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

/// <summary>Draws the projectiles the replicated casters have in flight.</summary>
internal sealed partial class WorldView
{
    private const int ProjectileSize = 512;

    private void AddProjectiles(DrawListBuilder overlays)
    {
        foreach (ReplicaEntity entity in _replica.Entities)
        {
            foreach (ProjectileView shot in entity.Casting.Projectiles)
            {
                var sprite = _content.Definitions.Spells.TryGet(shot.Spell, out SpellDefinition? spell)
                    ? spell.ProjectileSprite
                    : default;
                var area = new RectF(
                    shot.X - (ProjectileSize / 2), shot.Y - (ProjectileSize / 2), ProjectileSize, ProjectileSize);
                if (sprite.IsEmpty)
                {
                    overlays.Add(new DrawQuad(area, new Rgba(255, 200, 80, 255), SceneLayers.Characters, shot.Y));
                }
                else
                {
                    overlays.Add(new DrawSprite(sprite, area, null, SceneLayers.Characters, shot.Y, Rgba.White, SpriteFlip.None));
                }
            }
        }
    }
}
