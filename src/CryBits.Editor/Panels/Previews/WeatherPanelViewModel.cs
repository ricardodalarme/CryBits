using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Editor.Rendering;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;

namespace CryBits.Editor.Panels.Previews;

/// <summary>The weather falling over the map where new characters start.</summary>
internal sealed class WeatherPanelViewModel(EditorAssetImageSource images) : ScenePanelViewModel(images)
{
    private const int Zoom = 2;

    private WeatherDefinition? _weather;
    private MapSceneBuilder? _maps;

    public override string Title => "Weather preview";

    protected override bool Show(object? definition, ContentSnapshot draft)
    {
        _weather = definition as WeatherDefinition;
        _maps = new MapSceneBuilder(draft.Assets, draft.Rules.TileSize);
        Caption = _weather is { Sound: not null } or { Thunder: not null } ? "Sounds play in the game, not here." : "";
        return _weather is not null;
    }

    protected override (DrawList List, CameraView Camera)? Draw(int width, int height)
    {
        if (Game is not { } game || _weather is not { } weather || _maps is null)
        {
            return null;
        }

        var tile = WorldUnits.PerTile;
        var pixel = Math.Max(1, tile / Math.Max(1, game.Rules.TileSize));
        var map = PreviewStage.StartMap(game);
        var middle = map is null ? default : PreviewStage.Start(map);
        var camera = new CameraView(
            middle.X - (width * pixel / Zoom / 2),
            middle.Y - (height * pixel / Zoom / 2),
            Zoom,
            pixel,
            width,
            height
        );
        var view = camera.VisibleWorld;
        var area = new RectF(view.X, view.Y, view.Width, view.Height);
        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(camera));
        if (map is null)
        {
            PreviewStage.AddGround(builder, view, Effects.EffectBackground.Day);
        }
        else
        {
            PreviewStage.AddMap(builder, game, map, _maps);
        }

        if (weather.FogPicture is { } fog && game.Assets.TryGet(fog, out var picture))
        {
            WeatherField.AddFog(
                builder,
                view,
                pixel,
                fog,
                picture.Width,
                picture.Height,
                weather.FogOpacity / 100f,
                Seconds
            );
        }

        WeatherField.AddParticles(builder, view, pixel, weather, Seconds, 1);
        var flash = WeatherField.Lightning(weather.LightningPerMinute, Seconds, out _);
        var darkness = (int)Math.Round(weather.Darkness * (1 - (flash * 0.8f)));
        if (darkness > 0)
        {
            new LightField().Add(
                builder,
                view,
                tile / 4,
                LightField.Darkness(darkness),
                [],
                (ulong)(Seconds * TickRate.DefaultHertz)
            );
        }

        if (flash > 0)
        {
            var alpha = (byte)(0.45f * flash * 255f);
            builder.Add(new DrawQuad(area, new Rgba(225, 232, 255, alpha), SceneLayers.Flash, 0));
        }

        return (builder.Build(), camera);
    }
}
