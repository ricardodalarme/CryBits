using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Client.World;

internal sealed partial class WorldView
{
    // The pictures of the event pages the player sees, one on each tile an event covers.
    private void AddEvents(DrawListBuilder overlays, MapContent map)
    {
        if (!_replica.TryGet(_player, out var self) || self.Events.Map != map.Definition.Id)
        {
            return;
        }

        var events = map.Definition.Events;
        foreach (var seen in self.Events.Seen)
        {
            if (
                seen.Placement >= events.Length
                || !_content.Definitions.Events.TryGet(events[seen.Placement].Event, out var definition)
                || seen.Page >= definition.Pages.Length
                || definition.Pages[seen.Page] is not { Picture.IsEmpty: false } page
            )
            {
                continue;
            }

            var placement = events[seen.Placement];
            var layer = page.Layer switch
            {
                EventLayer.Below => SceneLayers.GroundEntities,
                EventLayer.Above => SceneLayers.Fringe,
                _ => SceneLayers.Characters,
            };
            for (var y = 0; y < placement.Height; y++)
            {
                for (var x = 0; x < placement.Width; x++)
                {
                    var left = (placement.Position.X + x) * WorldUnits.PerTile;
                    var top = (placement.Position.Y + y) * WorldUnits.PerTile;
                    overlays.Add(
                        new DrawSprite(
                            page.Picture,
                            new RectF(left, top, WorldUnits.PerTile, WorldUnits.PerTile),
                            null,
                            layer,
                            top + (WorldUnits.PerTile / 2),
                            Rgba.White,
                            SpriteFlip.None
                        )
                    );
                }
            }
        }
    }
}
