using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

/// <summary>Draws the projectiles the replicated casters have in flight.</summary>
internal sealed partial class WorldView
{
    private const int ProjectileSize = 512;
    private const int ShaftWidth = 96;

    private void AddProjectiles(DrawListBuilder overlays)
    {
        foreach (ReplicaEntity entity in _replica.Entities)
        {
            foreach (ProjectileView shot in entity.Casting.Projectiles)
            {
                // A shot of a weapon travels under the identity of its item, or of the NPC that fired it.
                var weapon = _content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(shot.Spell.Value), out var item)
                    ? item.Weapon
                    : _content.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(shot.Spell.Value), out var archer)
                        ? archer.Weapon
                        : null;
                var sprite = _content.Definitions.Spells.TryGet(shot.Spell, out SpellDefinition? spell)
                    ? spell.ProjectileSprite
                    : weapon?.ProjectileSprite ?? default;
                var area = new RectF(
                    shot.X - (ProjectileSize / 2), shot.Y - (ProjectileSize / 2), ProjectileSize, ProjectileSize);
                if (sprite.IsEmpty && weapon is not null)
                {
                    // An arrow without a picture is a thin shaft along the way it flies.
                    var across = Math.Abs(shot.VelocityX) >= Math.Abs(shot.VelocityY);
                    var (width, height) = across ? (ProjectileSize, ShaftWidth) : (ShaftWidth, ProjectileSize);
                    var shaft = new RectF(shot.X - (width / 2), shot.Y - (height / 2), width, height);
                    overlays.Add(new DrawQuad(shaft, new Rgba(235, 220, 180, 255), SceneLayers.Characters, shot.Y));
                }
                else if (sprite.IsEmpty)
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
