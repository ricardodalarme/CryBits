using CryBits.Client.Screens;
using CryBits.Client.Interface;
using CryBits.Client.Settings;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Map;
using Gum.DataTypes;
using Gum.GueDeriving;
using Gum.Managers;
using Gum.Wireframe;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Maps;

/// <summary>
/// The corner minimap HUD widget: zoom and shape, changed in the settings window, and per-map visibility.
/// </summary>
public sealed class MinimapWindow(ScreenContext context) : ClientWindow(context)
{
    /// <summary>The logical Gum canvas size of the square/round minimap surface.</summary>
    public const int SurfaceSize = 152;

    private GraphicalUiElement? _canvas;
    private SpriteRuntime? _surface;

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Fixed;

    /// <summary>The current minimap zoom level, from <see cref="ClientOptions.MinimumMinimapZoom"/> to <see cref="ClientOptions.MaximumMinimapZoom"/>.</summary>
    public int Zoom => Context.Options.Current.MinimapZoom;

    /// <summary>Whether the minimap is drawn round rather than square.</summary>
    public bool IsRound => Context.Options.Current.MinimapRound;

    /// <summary>Whether the minimap should be drawn on the active screen right now.</summary>
    public bool IsVisibleOnHud
    {
        get
        {
            if (Context.IsModalOpen || Context.Self is null)
            {
                return false;
            }

            MapId currentId = Context.World.CurrentMap;
            if (currentId.IsEmpty)
            {
                return false;
            }

            var maps = Context.Content.Maps.Items;
            for (var i = 0; i < maps.Count; i++)
            {
                MapDefinition definition = maps[i].Definition;
                if (definition.Id == currentId)
                {
                    return definition.Minimap.Enabled;
                }
            }

            return false;
        }
    }

    /// <summary>Zooms in one step toward the player and saves the preference.</summary>
    public void ZoomIn() => SetZoom(Zoom + 1);

    /// <summary>Zooms out one step to show more of the map and saves the preference.</summary>
    public void ZoomOut() => SetZoom(Zoom - 1);

    /// <summary>Sets the minimap zoom level, clamped to the valid range, and saves the preference.</summary>
    /// <param name="zoom">The requested zoom level.</param>
    public void SetZoom(int zoom)
    {
        int clamped = Math.Clamp(zoom, ClientOptions.MinimumMinimapZoom, ClientOptions.MaximumMinimapZoom);
        if (clamped == Zoom)
        {
            return;
        }

        Context.Options.Apply(Context.Options.Current with { MinimapZoom = clamped }, messageKey: null);
        Context.Changed();
    }

    /// <summary>Switches the minimap between round and square and saves the preference.</summary>
    public void ToggleShape()
    {
        Context.Options.Apply(
            Context.Options.Current with { MinimapRound = !IsRound },
            messageKey: null);
        Context.Changed();
    }

    /// <summary>The marks of the current map.</summary>
    public MapMarkBook Marks => Context.Game.Marks;

    /// <summary>Writes a note where the minimap was chosen, or takes the note there away.</summary>
    /// <param name="across">How far across the minimap, from 0 at the left to 1 at the right.</param>
    /// <param name="down">How far down the minimap, from 0 at the top to 1 at the bottom.</param>
    public void Mark(float across, float down)
    {
        if (!IsVisibleOnHud || Context.Self is not { } self)
        {
            return;
        }

        int span = MinimapSceneBuilder.VisibleSpanTiles(Zoom) * WorldUnits.PerTile;
        WorldPosition focus = Context.Content.Maps.TryGet(Context.World.CurrentMap, out MapContent? map)
            ? MinimapSceneBuilder.Focus(map.Definition.Bounds, self.Position.World, Zoom, IsRound)
            : self.Position.World;
        var at = new WorldPosition(
            focus.X + (int)((across - 0.5f) * span),
            focus.Y + (int)((down - 0.5f) * span));

        // Within a twenty-fourth of the view either way, about the size of the flag on screen.
        Marks.ToggleNote(at, span / 24, string.Empty);
    }

    /// <inheritdoc />
    public override void Shown(string screen, GumInterface ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        _canvas = null;
        _surface = null;
        if (screen != "Hud" || ui.ElementOrNull("MinimapCanvas") is not { } canvas)
        {
            return;
        }

        _canvas = canvas;
        var sprite = new SpriteRuntime
        {
            Name = "MinimapSurface",
            Width = 0,
            WidthUnits = DimensionUnitType.RelativeToParent,
            Height = 0,
            HeightUnits = DimensionUnitType.RelativeToParent,
            TextureAddress = TextureAddress.EntireTexture,
            Visible = false,
        };
        canvas.Children.Add(sprite);
        _surface = sprite;
    }

    /// <summary>Assigns the rendered minimap texture to the Gum surface for this frame.</summary>
    /// <param name="texture">The rendered minimap texture, or <see langword="null"/> when hidden.</param>
    internal void AttachTexture(Texture2D? texture)
    {
        if (_surface is null)
        {
            return;
        }

        _surface.Texture = texture;
        _surface.Visible = texture is not null;
    }

    /// <inheritdoc />
    public override void ReadWorldKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (!IsVisibleOnHud)
        {
            return;
        }

        if (keys.Pressed(Keys.OemPlus) || keys.Pressed(Keys.Add))
        {
            ZoomIn();
        }
        else if (keys.Pressed(Keys.OemMinus) || keys.Pressed(Keys.Subtract))
        {
            ZoomOut();
        }

        if (_canvas is not { Visible: true } canvas || Gum.GumService.Default.Cursor is not { } cursor
            || (cursor.ScrollWheelChange == 0 && !cursor.SecondaryClick))
        {
            return;
        }

        float across = (cursor.XRespectingGumZoomAndBounds() - canvas.AbsoluteLeft) / canvas.AbsoluteWidth;
        float down = (cursor.YRespectingGumZoomAndBounds() - canvas.AbsoluteTop) / canvas.AbsoluteHeight;
        if (across is < 0 or > 1 || down is < 0 or > 1)
        {
            return;
        }

        if (cursor.SecondaryClick)
        {
            Mark(across, down);
        }
        else if (cursor.ScrollWheelChange > 0)
        {
            ZoomIn();
        }
        else
        {
            ZoomOut();
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        ArgumentNullException.ThrowIfNull(b);
        var texts = Context.Texts;
        b.Flags["minimap.visible"] = () => IsVisibleOnHud;
        b.Values["minimap.shape"] = () => IsRound
            ? texts.Local("ui.minimap.round", "Round")
            : texts.Local("ui.minimap.square", "Square");
        b.Actions["rpg.minimap_zoom_in"] = ZoomIn;
        b.Actions["rpg.minimap_zoom_out"] = ZoomOut;
        b.Actions["rpg.minimap_shape"] = ToggleShape;
    }
}
