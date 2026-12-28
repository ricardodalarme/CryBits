using System.Globalization;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Shared;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Rendering.Map;
using Gum.DataTypes;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Managers;
using Gum.Wireframe;
using Microsoft.Xna.Framework.Graphics;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Maps;

/// <summary>One place on the current map worth finding.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="Kind">What it is, in the player's language; empty when the name says it.</param>
/// <param name="Position">Where it is.</param>
public sealed record MapPlace(string Name, string Kind, WorldPosition Position);

/// <summary>
/// The map window: the whole current map with the names of its places, a search, the player's notes and
/// coordinates.
/// </summary>
/// <param name="context">What every window can see.</param>
public sealed class MapWindow(ScreenContext context) : ClientWindow(context)
{
    /// <summary>The list name of the places in the default interface.</summary>
    public const string PlacesList = "map.places";

    /// <summary>How many places the list shows at once.</summary>
    public const int PageSize = 9;

    private const int Labels = 32;

    private readonly List<TextRuntime> _labels = [];
    private readonly List<(float X, float Y, float Width, float Height)> _taken = [];
    private GraphicalUiElement? _canvas;
    private SpriteRuntime? _surface;
    private TextBox? _search;
    private TextBox? _note;
    private int _page;
    private TilePosition _shownTile;

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Map;

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => base.IsOpen;
        set
        {
            if (value != base.IsOpen)
            {
                Chosen = null;
                _page = 0;
                if (_search is not null)
                {
                    _search.Text = string.Empty;
                    _search.IsFocused = false;
                }

                if (_note is not null)
                {
                    _note.Text = string.Empty;
                    _note.IsFocused = false;
                }
            }

            base.IsOpen = value;
        }
    }

    /// <summary>"?", "!" or empty for a kind of NPC; the game sets it from the quest log.</summary>
    internal Func<ContentId<NpcDefinition>, string>? QuestMark { get; set; }

    /// <summary>The marks of the current map.</summary>
    public MapMarkBook Marks => Context.State<MapMarkBook>();

    /// <summary>The place the player picked, on the map or in the list.</summary>
    public WorldPosition? Chosen { get; private set; }

    /// <summary>What the player typed to search for.</summary>
    public string Search { get; set; } = string.Empty;

    private MapDefinition? Current =>
        Context.Content.Maps.TryGet(Context.World.CurrentMap, out var map) ? map.Definition : null;

    /// <summary>Picks a place.</summary>
    public void Choose(WorldPosition? place)
    {
        Chosen = place;
        Context.Changed();
    }

    /// <summary>The places on the current map that match the search, in the order they are listed.</summary>
    public IReadOnlyList<MapPlace> Places()
    {
        if (Current is not { Minimap.Enabled: true } map)
        {
            return [];
        }

        var places = new List<MapPlace>();
        var texts = Context.Texts;
        var npcs = Context.Content.Definitions.Npcs;
        foreach (var mark in Marks.Told)
        {
            var at = new WorldPosition(mark.X, mark.Y);
            switch (mark.Kind)
            {
                case MapMarkKind.Character:
                    var id = new ContentId<NpcDefinition>(mark.Subject);
                    if (npcs.TryGet(id, out var npc))
                    {
                        var kind = QuestMark?.Invoke(id) switch
                        {
                            "?" => texts.Local("ui.map.quest_ready", "Quest to hand in"),
                            "!" => texts.Local("ui.map.quest_offer", "Quest"),
                            _ => npc.Shop is not null ? texts.Local("ui.map.shop", "Shop") : string.Empty,
                        };
                        places.Add(new MapPlace(texts.Text(npc.Name), kind, at));
                    }

                    break;
                case MapMarkKind.Party:
                    places.Add(
                        new MapPlace(
                            Context.State<PlayerNames>().Name(new EntityKey(mark.Subject)),
                            texts.Local("ui.map.party", "Party"),
                            at
                        )
                    );
                    break;
                case MapMarkKind.Death:
                    places.Add(new MapPlace(texts.Local("ui.map.death", "Where you died"), string.Empty, at));
                    break;
                case MapMarkKind.Note:
                    places.Add(
                        new MapPlace(
                            mark.Text.Length > 0 ? mark.Text : texts.Local("ui.map.unnamed_note", "Marked place"),
                            texts.Local("ui.map.note", "Note"),
                            at
                        )
                    );
                    break;
            }
        }

        foreach (var exit in MinimapSceneBuilder.CollectExits(map))
        {
            if (Marks.IsSeen(exit.Position) && Context.Content.Maps.TryGet(exit.TargetMap, out var target))
            {
                places.Add(
                    new MapPlace(texts.Text(target.Definition.Name), texts.Local("ui.map.exit", "Exit"), exit.Position)
                );
            }
        }

        var search = Search.Trim();
        if (search.Length > 0)
        {
            places.RemoveAll(place =>
                !place.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                && !place.Kind.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            );
        }

        places.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return places;
    }

    /// <summary>Writes a note at the picked place, or where the player stands.</summary>
    public void AddNote()
    {
        if ((Chosen ?? Context.Self?.Position.World) is { } at)
        {
            Marks.AddNote(at, _note?.Text ?? string.Empty);
            _note?.Text = string.Empty;
        }
    }

    /// <summary>Takes away the note at the picked place, or where the player stands.</summary>
    public void RemoveNote()
    {
        if ((Chosen ?? Context.Self?.Position.World) is { } at && Marks.NoteNear(at, WorldUnits.PerTile) is { } note)
        {
            Marks.ToggleNote(new WorldPosition(note.X, note.Y), 0, string.Empty);
        }
    }

    /// <summary>The size of the picture to draw, or <see langword="null"/> while the window shows none.</summary>
    internal (int Width, int Height)? PictureSize(int interfaceScale)
    {
        if (!IsOpen || _canvas is not { } canvas)
        {
            return null;
        }

        var scale = Math.Clamp(interfaceScale, 1, 3);
        return ((int)canvas.AbsoluteWidth * scale, (int)canvas.AbsoluteHeight * scale);
    }

    /// <summary>Puts the drawn map on the window's surface.</summary>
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
    public override void Shown(string screen, GumInterface ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        (_canvas, _surface, _search, _note) = (null, null, null, null);
        _labels.Clear();
        if (screen != "Hud" || ui.ElementOrNull("MapCanvas") is not { } canvas)
        {
            return;
        }

        _canvas = canvas;
        _search = ui.ElementOrNull("MapSearchBox") is null ? null : ui.TextBox("MapSearchBox");
        _note = ui.ElementOrNull("MapNoteBox") is null ? null : ui.TextBox("MapNoteBox");
        var sprite = new SpriteRuntime
        {
            Name = "MapSurface",
            Width = 0,
            WidthUnits = DimensionUnitType.RelativeToParent,
            Height = 0,
            HeightUnits = DimensionUnitType.RelativeToParent,
            TextureAddress = TextureAddress.EntireTexture,
            Visible = false,
        };
        canvas.Children.Add(sprite);
        _surface = sprite;
        for (var index = 0; index < Labels; index++)
        {
            var label = new TextRuntime
            {
                Name = "MapLabel" + index.ToString(CultureInfo.InvariantCulture),
                Visible = false,
                WidthUnits = DimensionUnitType.RelativeToChildren,
                HeightUnits = DimensionUnitType.RelativeToChildren,
                Width = 0,
                Height = 0,
                OutlineThickness = 1,
                FontSize = 12,
            };
            canvas.Children.Add(label);
            _labels.Add(label);
        }
    }

    /// <inheritdoc />
    public override void Update()
    {
        if (!IsOpen || _canvas is not { } canvas)
        {
            return;
        }

        if (Context.Self?.Position.World.ToTile() is { } here && here != _shownTile)
        {
            _shownTile = here;
            Context.Changed();
        }

        var typed = _search?.Text ?? string.Empty;
        if (typed != Search)
        {
            Search = typed;
            _page = 0;
            Context.Changed();
        }

        var places = Places();
        MapFit fit = default;
        if (Current is { } map)
        {
            fit = MinimapSceneBuilder.Fit(map.Bounds, (int)canvas.AbsoluteWidth, (int)canvas.AbsoluteHeight);
        }

        _taken.Clear();
        for (var index = 0; index < _labels.Count; index++)
        {
            var label = _labels[index];
            label.Visible = index < places.Count;
            if (index < places.Count)
            {
                var at = fit.ToPicture(places[index].Position);
                label.Text = places[index].Name;
                // Under the mark, and kept inside the picture.
                label.X = Math.Clamp(
                    at.X - (label.AbsoluteWidth / 2),
                    0,
                    Math.Max(0, canvas.AbsoluteWidth - label.AbsoluteWidth)
                );
                label.Y = MapLabels.Place(
                    _taken,
                    label.X,
                    at.Y + 8,
                    label.AbsoluteWidth,
                    label.AbsoluteHeight,
                    canvas.AbsoluteHeight
                );
            }
        }
    }

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (!IsOpen)
        {
            return false;
        }

        // A box the player is typing in keeps every key.
        foreach (var box in (ReadOnlySpan<TextBox?>)[_search, _note])
        {
            if (box is { IsFocused: true })
            {
                if (keys.Pressed(Keys.Escape) || keys.Pressed(Keys.Enter))
                {
                    if (keys.Pressed(Keys.Enter) && box == _note)
                    {
                        AddNote();
                    }

                    box.IsFocused = false;
                }

                return true;
            }
        }

        ReadPointer();
        return false;
    }

    // A click picks a place on the map; a right click writes a note there or takes it away.
    private void ReadPointer()
    {
        if (
            _canvas is not { } canvas
            || Current is not { } map
            || Gum.GumService.Default.Cursor is not { } cursor
            || !(cursor.PrimaryClick || cursor.SecondaryClick)
        )
        {
            return;
        }

        var x = cursor.XRespectingGumZoomAndBounds() - canvas.AbsoluteLeft;
        var y = cursor.YRespectingGumZoomAndBounds() - canvas.AbsoluteTop;
        var fit = MinimapSceneBuilder.Fit(map.Bounds, (int)canvas.AbsoluteWidth, (int)canvas.AbsoluteHeight);
        if (fit.ToWorld(x, y) is not { } at)
        {
            return;
        }

        Choose(at);
        if (cursor.SecondaryClick)
        {
            // As far as the flag reaches on screen.
            Marks.ToggleNote(at, (int)(8 / fit.Scale), _note?.Text ?? string.Empty);
        }
    }

    private string Coordinates()
    {
        if (Context.Self is not { } self)
        {
            return string.Empty;
        }

        var here = self.Position.World.ToTile();
        var text = Context.Texts.Format("ui.map.you_at", "You: {0}, {1}", here.X, here.Y);
        if (Chosen is { } chosen)
        {
            var tile = chosen.ToTile();
            text += "   " + Context.Texts.Format("ui.map.chosen_at", "Chosen: {0}, {1}", tile.X, tile.Y);
        }

        return text;
    }

    private List<ListEntry> Rows()
    {
        var places = Places();
        var pages = Math.Max(1, (places.Count + PageSize - 1) / PageSize);
        _page %= pages;
        var rows = new List<ListEntry>(PageSize);
        for (var index = _page * PageSize; index < places.Count && rows.Count < PageSize; index++)
        {
            var place = places[index];
            var chosen = Chosen == place.Position ? "> " : string.Empty;
            var text = place.Kind.Length > 0 ? $"{chosen}{place.Name} ({place.Kind})" : chosen + place.Name;
            rows.Add(new ListEntry(text, () => Choose(place.Position)));
        }

        return rows;
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var texts = Context.Texts;
        bindings.Flags["window.map"] = () => IsOpen;
        bindings.Flags["map.more.visible"] = () => Places().Count > PageSize;
        bindings.Values["map.coords"] = Coordinates;
        bindings.Values["map.hint"] = () =>
            Current is { Minimap.Enabled: false }
                ? texts.Local("ui.map.none", "This place cannot be mapped.")
                : texts.Local("ui.map.hint", "Right click to write or remove a note.");
        bindings.Values["map.search_box"] = () => texts.Local("ui.map.search", "Search");
        bindings.Values["map.note_box"] = () => texts.Local("ui.map.note_text", "Note text");
        bindings.Values["map.note_add"] = () => texts.Local("ui.map.note_add", "Add note");
        bindings.Values["map.note_remove"] = () => texts.Local("ui.map.note_remove", "Remove");
        bindings.Values["map.more"] = () => texts.Local("ui.map.more", "More");
        bindings.Lists[PlacesList] = Rows;
        bindings.Actions["rpg.toggle_map"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_map"] = () => IsOpen = false;
        bindings.Actions["rpg.map_note_add"] = AddNote;
        bindings.Actions["rpg.map_note_remove"] = RemoveNote;
        bindings.Actions["rpg.map_more"] = () => _page++;
    }
}
