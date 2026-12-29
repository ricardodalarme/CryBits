using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Map;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.World;

/// <summary>The corner minimap, the whole-map picture and the faces portraits show.</summary>
internal sealed class WorldMinimap : IDisposable
{
    private readonly WorldView _view;
    private readonly MinimapRenderer _minimap;
    private readonly PortraitRenderer _portraits;

    public WorldMinimap(WorldView view, GraphicsDevice device)
    {
        _view = view;
        _minimap = new MinimapRenderer(device, view.Scenes, view.Renderer, view.Batch);
        _portraits = new PortraitRenderer(
            device,
            view.Renderer,
            view.Content,
            new MapSceneBuilder(view.Content.Assets, view.Content.Rules.TileSize).ToWorldUnits(1)
        );
    }

    public Texture2D? Picture(Interface.Portrait portrait) => _portraits.Picture(portrait);

    public Texture2D? RenderMinimap(MapContent map, EntityKey player, Maps.MinimapWindow window, int interfaceScale)
    {
        if (!window.IsVisibleOnHud || !_view.Replica.TryGet(player, out var self))
        {
            return null;
        }

        _view.PlayerKey = player;
        var focus = _view.Placement(self);
        var facing =
            _view.Prediction() is { } predicted && predicted.Position.Facing != Direction.None
                ? predicted.Position.Facing
                : self.Position.Facing;
        return _minimap.Render(
            map,
            _view.Content.Revision,
            focus,
            facing,
            window.Zoom,
            window.IsRound,
            interfaceScale,
            window.Marks.Collect(_view.QuestMark),
            window.Marks
        );
    }

    public Texture2D? RenderWholeMap(MapContent map, EntityKey player, Maps.MapWindow window, int interfaceScale)
    {
        if (window.PictureSize(interfaceScale) is not { } size || !_view.Replica.TryGet(player, out var self))
        {
            return null;
        }

        _view.PlayerKey = player;
        window.QuestMark = _view.QuestMark;
        return _minimap.RenderWhole(
            map,
            _view.Content.Revision,
            _view.Placement(self),
            self.Position.Facing,
            size.Width,
            size.Height,
            interfaceScale,
            window.Marks.Collect(_view.QuestMark),
            window.Chosen,
            window.Marks
        );
    }

    public void Dispose()
    {
        _minimap.Dispose();
        _portraits.Dispose();
    }
}
