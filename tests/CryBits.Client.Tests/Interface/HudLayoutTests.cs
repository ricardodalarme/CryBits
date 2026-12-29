using System.Text.Json;
using CryBits.Client.Interface;
using CryBits.Client.Settings;
using CryBits.Content.Definitions.Items;
using CryBits.Gameplay.Shared.Hotbar;
using Gum.Managers;
using Gum.Wireframe;
using RenderingLibrary.Graphics;

namespace CryBits.Client.Tests.Interface;

/// <summary>
/// Checks the starter game's HUD geometry without opening a window. The two canvases are a 1280x720 window
/// and the smallest one, 960x540, which is also what 1920x1080 shows at twice the size.
/// </summary>
public sealed class HudLayoutTests
{
    private static readonly string[] FixedHud =
    [
        "Vitals",
        "TargetFrame",
        "Chat",
        "QuestTracker",
        "HotbarWindow",
        "CharacterButton",
        "InventoryButton",
        "PartyButton",
        "TradeButton",
        "SettingsButton",
    ];

    [Fact]
    public void Grid_cells_stay_in_rows_after_the_list_was_stacked()
    {
        // An item list with no rows yet is a stacked button list; the grid must undo that.
        var container = new GraphicalUiElement(new InvisibleRenderable())
        {
            Width = 276,
            Height = 230,
            ChildrenLayout = ChildrenLayout.TopToBottomStack,
        };
        var layout = new ItemGridLayout(276, 42, 42, 4);
        var cells = new List<GraphicalUiElement>();
        ItemGridPlacement.PrepareContainer(container);
        for (var index = 0; index < 30; index++)
        {
            var cell = new GraphicalUiElement(new InvisibleRenderable());
            container.Children.Add(cell);
            ItemGridPlacement.Place(cell, layout.Cell(index));
            cells.Add(cell);
        }

        container.UpdateLayout();

        for (var index = 0; index < cells.Count; index++)
        {
            Assert.Equal(index % 6 * 46, cells[index].AbsoluteLeft);
            Assert.Equal(index / 6 * 46, cells[index].AbsoluteTop);
        }
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(960, 540)]
    public void Item_grids_fit_their_windows(int width, int height)
    {
        var hud = Hud.Load(width, height);
        foreach (
            var (grid, window, count) in new[]
            {
                ("InventorySlots", "InventoryWindow", 30),
                ("InventorySlots", "InventoryWindow", 40),
                ("EquipmentSlots", "CharacterWindow", EquipmentSlotCatalog.MaxTotalSlots),
                ("ShopStock", "ShopWindow", 18),
                ("HotbarSlots", "HotbarWindow", HotbarState.Capacity),
                ("TradeInventory", "TradeWindow", 30),
                ("TradeYourOffers", "TradeWindow", 11),
                ("TradeTheirOffers", "TradeWindow", 11),
            }
        )
        {
            var area = hud.Rect(grid);
            var layout = new ItemGridLayout(
                (int)area.Width,
                hud.Int(grid, "CellWidth"),
                hud.Int(grid, "CellHeight"),
                hud.Int(grid, "CellGap")
            );
            var cells = Enumerable
                .Range(0, count)
                .Select(layout.Cell)
                .Select(cell => new Rect(area.X + cell.X, area.Y + cell.Y, cell.Width, cell.Height))
                .ToList();

            Assert.All(cells, cell => Assert.True(hud.Rect(window).Contains(cell), $"{grid} {cell} leaves {window}"));
            Assert.All(cells, cell => Assert.Single(cells, cell.Overlaps));
        }
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(960, 540)]
    public void The_fixed_hud_and_the_item_windows_do_not_cover_each_other(int width, int height)
    {
        var hud = Hud.Load(width, height);
        string[] names = [.. FixedHud, "InventoryWindow", "ShopWindow"];
        var overlaps =
            from first in Enumerable.Range(0, names.Length)
            from second in Enumerable.Range(first + 1, names.Length - first - 1)
            where hud.Rect(names[first]).Overlaps(hud.Rect(names[second]))
            select names[first] + " / " + names[second];

        Assert.Empty(overlaps);
        Assert.All(names, name => Assert.True(new Rect(0, 0, width, height).Contains(hud.Rect(name)), name));
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1512, 816)]
    [InlineData(1920, 1080)]
    public void Trade_and_inventory_open_leave_every_control_reachable(int width, int height)
    {
        var scale = Display.InterfaceScale(width, height);
        var canvasWidth = width / scale;
        var canvasHeight = height / scale;
        var hud = Hud.Load(canvasWidth, canvasHeight);
        var screen = new Rect(0, 0, canvasWidth, canvasHeight);
        string[] names = [.. FixedHud, "InventoryWindow", "TradeWindow"];
        var overlaps =
            from first in Enumerable.Range(0, names.Length)
            from second in Enumerable.Range(first + 1, names.Length - first - 1)
            where hud.Rect(names[first]).Overlaps(hud.Rect(names[second]))
            select names[first] + " / " + names[second];

        Assert.Empty(overlaps);
        Assert.All(names, name => Assert.True(screen.Contains(hud.Rect(name)), name));

        // The status has no fixed height and wraps: "Bruna wants to trade..." takes two 18-pixel lines.
        Assert.True(
            hud.Int("TradeWindowNearbyTitle", "Y") - hud.Int("TradeWindowStatus", "Y") >= 36,
            "TradeWindowStatus needs room for two lines above TradeWindowNearbyTitle"
        );
    }

    [Theory]
    [InlineData(1280, 720, 4)]
    [InlineData(1512, 816, 4)]
    [InlineData(1920, 1080, 4)]
    [InlineData(1280, 720, 8)]
    [InlineData(1920, 1080, 8)]
    public void Trade_nearby_fits_many_players_without_overlapping_titles_or_bag(int width, int height, int playerCount)
    {
        var scale = Display.InterfaceScale(width, height);
        var hud = Hud.Load(width / scale, height / scale);
        var nearby = hud.Rect("TradeNearby");
        var bagTitle = hud.Rect("TradeWindowBagTitle");
        var bag = hud.Rect("TradeInventory");
        var spacing = hud.Has("TradeNearby", "StackSpacing") ? hud.Int("TradeNearby", "StackSpacing") : 2f;

        var layout = GumInterface.ComputeButtonListLayout(nearby.Width, nearby.Height, spacing, playerCount);

        Assert.Equal(playerCount, layout.VisibleCount);
        var rows = new List<Rect>(layout.VisibleCount);
        for (var index = 0; index < layout.VisibleCount; index++)
        {
            var col = layout.Columns > 1 ? index % layout.Columns : 0;
            var row = layout.Columns > 1 ? index / layout.Columns : index;
            var rect = new Rect(
                nearby.X + (col * (layout.RowWidth + spacing)),
                nearby.Y + (row * (layout.RowHeight + spacing)),
                layout.RowWidth,
                layout.RowHeight
            );
            Assert.True(nearby.Contains(rect), $"TradeNearby:{index} {rect} leaves TradeNearby {nearby}");
            Assert.False(
                rect.Overlaps(bagTitle),
                $"TradeNearby:{index} {rect} overlaps TradeWindowBagTitle {bagTitle}"
            );
            Assert.False(rect.Overlaps(bag), $"TradeNearby:{index} {rect} overlaps TradeInventory {bag}");
            rows.Add(rect);
        }

        Assert.All(rows, row => Assert.Single(rows, row.Overlaps));
    }

    // Beside a shop, a trade or a bank the character window shrinks to the worn items, clear of them all.
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(960, 540)]
    public void Worn_items_stay_beside_the_bag_shop_trade_and_bank(int width, int height)
    {
        var hud = Hud.Load(width, height);
        var window = hud.Rect("CharacterWindow");
        var compact = new Rect(
            window.X,
            window.Y,
            hud.Int("CharacterCompact", "Width"),
            hud.Int("CharacterCompact", "Height")
        );
        var cell = hud.Int("EquipmentSlots", "CellWidth");
        var gap = hud.Int("EquipmentSlots", "CellGap");
        var left = hud.Int("EquipmentSlots", "X");
        var room = hud.Int("EquipmentSlots", "Width"); // Relative to the window: a margin.

        // One row in the full window; the sample's eight slots stay one row in the shrunk one.
        var full = new ItemGridLayout((int)window.Width + room, cell, cell, gap);
        var shrunk = new ItemGridLayout((int)compact.Width + room, cell, cell, gap);
        Assert.Equal(1, full.Rows(EquipmentSlotCatalog.MaxTotalSlots));
        Assert.Equal(1, shrunk.Rows(8));
        var last = shrunk.Cell(EquipmentSlotCatalog.MaxTotalSlots - 1);
        Assert.InRange(hud.Int("EquipmentSlots", "Y") + last.Y + last.Height, 0, (int)compact.Height);
        Assert.InRange(left + last.X + last.Width, 0, (int)compact.Width);

        Assert.False(window.Overlaps(hud.Rect("InventoryWindow")));
        foreach (var other in new[] { "InventoryWindow", "ShopWindow", "TradeWindow", "BankWindow" })
        {
            Assert.False(compact.Overlaps(hud.Rect(other)), other);
        }
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(960, 540)]
    public void The_hotbar_sits_in_the_top_right_corner(int width, int height)
    {
        var hotbar = Hud.Load(width, height).Rect("HotbarWindow");

        Assert.Equal(width - 10, hotbar.X + hotbar.Width);
        Assert.Equal(4, hotbar.Y);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(960, 540)]
    public void Every_window_fits_the_canvas(int width, int height)
    {
        var hud = Hud.Load(width, height);
        var screen = new Rect(0, 0, width, height);

        Assert.All(
            hud.Names.Where(name =>
                    name.EndsWith("Window", StringComparison.Ordinal)
                    && hud.Has(name, "Width")
                    && hud.Has(name, "Height")
                )
                .Append("Dialogue"),
            name => Assert.True(screen.Contains(hud.Rect(name)), $"{name} {hud.Rect(name)}")
        );
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    public void A_long_chat_stays_inside_the_chat_window(int width, int height)
    {
        var hud = Hud.Load(width, height);
        var chat = hud.Rect("Chat");
        var log = hud.Rect("ChatLog");

        Assert.True(log.Width > 0 && log.Height > 0);
        Assert.True(chat.Contains(log), $"ChatLog {log} leaves Chat {chat}");
        Assert.True(hud.Int("ChatLog", "MaxNumberOfLines") > 0, "ChatLog must limit its visible lines");
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1512, 816)]
    [InlineData(1920, 1080)]
    public void Quest_tracker_and_inventory_never_overlap_with_a_quest_active(int width, int height)
    {
        var hud = Hud.Load(width, height);
        var screen = new Rect(0, 0, width, height);
        var tracker = hud.Rect("QuestTracker");
        var inventory = hud.Rect("InventoryWindow");

        Assert.True(tracker.Width > 0 && tracker.Height > 0);
        Assert.True(inventory.Width > 0 && inventory.Height > 0);
        Assert.False(tracker.Overlaps(inventory), $"QuestTracker {tracker} overlaps InventoryWindow {inventory}");
        Assert.True(screen.Contains(tracker), $"QuestTracker {tracker} leaves the window");
        Assert.True(screen.Contains(inventory), $"InventoryWindow {inventory} leaves the window");
    }

    [Fact]
    public void Every_list_is_a_grid_or_stacks_its_rows()
    {
        var hud = Hud.Load(1280, 720);

        Assert.All(hud.Names.Where(name => hud.Has(name, "ListName")), name =>
            Assert.True(
                hud.Has(name, "CellComponent")
                    || (hud.Has(name, "ChildrenLayout") && hud.Int(name, "ChildrenLayout") != 0),
                name
            )
        );
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1512, 816)]
    [InlineData(1920, 1080)]
    public void Party_window_never_covers_chat_or_the_fixed_hud(int width, int height)
    {
        var hud = Hud.Load(width, height);
        var screen = new Rect(0, 0, width, height);
        var party = hud.Rect("PartyWindow");

        Assert.True(screen.Contains(party), $"PartyWindow {party} leaves the window");
        foreach (var name in FixedHud)
        {
            Assert.False(party.Overlaps(hud.Rect(name)), $"PartyWindow {party} overlaps {name} {hud.Rect(name)}");
        }
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1512, 816)]
    [InlineData(1920, 1080)]
    public void Settings_window_contents_fit_and_the_mute_button_never_covers_its_label(int width, int height)
    {
        var hud = Hud.Load(width, height);
        var screen = new Rect(0, 0, width, height);
        var window = hud.Rect("SettingsWindow");

        Assert.True(screen.Contains(window), $"SettingsWindow {window} leaves the window");
        Assert.False(
            hud.Rect("SettingsMuteLabel").Overlaps(hud.Rect("SettingsMuteButton")),
            $"SettingsMuteLabel {hud.Rect("SettingsMuteLabel")} overlaps SettingsMuteButton {hud.Rect("SettingsMuteButton")}"
        );
        foreach (
            var child in new[]
            {
                "SettingsWindowTitle",
                "SettingsWindowClose",
                "SettingsWindowStatus",
                "SettingsVolumeLabel",
                "SettingsVolumeDown",
                "SettingsVolumeUp",
                "SettingsMusicLabel",
                "SettingsMusicDown",
                "SettingsMusicUp",
                "SettingsSoundLabel",
                "SettingsSoundDown",
                "SettingsSoundUp",
                "SettingsScaleLabel",
                "SettingsScaleButton",
                "SettingsMuteLabel",
                "SettingsMuteButton",
                "SettingsOpenKeysButton",
            }
        )
        {
            Assert.True(window.Contains(hud.Rect(child)), $"{child} {hud.Rect(child)} leaves SettingsWindow {window}");
        }

        foreach (var name in FixedHud)
        {
            Assert.False(window.Overlaps(hud.Rect(name)), $"SettingsWindow {window} overlaps {name} {hud.Rect(name)}");
        }
    }

    private readonly record struct Rect(float X, float Y, float Width, float Height)
    {
        public bool Overlaps(Rect other) =>
            X < other.X + other.Width && other.X < X + Width && Y < other.Y + other.Height && other.Y < Y + Height;

        public bool Contains(Rect other) =>
            other.X >= X && other.Y >= Y && other.X + other.Width <= X + Width && other.Y + other.Height <= Y + Height;
    }

    private sealed class Hud(Dictionary<string, JsonElement> values, int width, int height)
    {
        public IEnumerable<string> Names =>
            values.Keys.Select(key => key[..key.IndexOf('.', StringComparison.Ordinal)]).Distinct();

        public static Hud Load(int width, int height)
        {
            using var file = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(StarterGameContentTests.SampleRoot(), "ui", "Screens", "Hud.gusj"))
            );
            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (
                var variable in file.RootElement.GetProperty("States")[0].GetProperty("Variables").EnumerateArray()
            )
            {
                foreach (
                    var property in variable
                        .EnumerateObject()
                        .Where(p => p.Name.StartsWith("ValueAs", StringComparison.Ordinal))
                )
                {
                    values[variable.GetProperty("Name").GetString()!] = property.Value.Clone();
                }
            }

            return new Hud(values, width, height);
        }

        public bool Has(string name, string property) => values.ContainsKey(name + "." + property);

        public int Int(string name, string property)
        {
            var value = values[name + "." + property];
            return value.ValueKind == JsonValueKind.String
                ? int.Parse(value.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                : (int)value.GetDouble();
        }

        // The anchors the default screens use: 0/1 from the left/top, 4/5 from the right/bottom, 6/7 centred.
        public Rect Rect(string name)
        {
            var parent = values.TryGetValue(name + ".Parent", out var parentName)
                ? Rect(parentName.GetString()!)
                : new Rect(0, 0, width, height);
            // A width or height "relative to parent" adds to the parent's.
            var ownWidth =
                Size(name, "Width") + (Has(name, "WidthUnits") && Int(name, "WidthUnits") == 2 ? parent.Width : 0);
            var ownHeight =
                Size(name, "Height") + (Has(name, "HeightUnits") && Int(name, "HeightUnits") == 2 ? parent.Height : 0);
            return new Rect(
                Position(name, "X", parent.X, parent.Width, ownWidth),
                Position(name, "Y", parent.Y, parent.Height, ownHeight),
                ownWidth,
                ownHeight
            );
        }

        private float Size(string name, string property) =>
            values.TryGetValue(name + "." + property, out var value) ? (float)value.GetDouble() : 0;

        private float Position(string name, string axis, float start, float length, float size)
        {
            var units = Has(name, axis + "Units") ? Int(name, axis + "Units") : 0;
            var origin = Has(name, axis + "Origin") ? Int(name, axis + "Origin") : 0;
            var anchor =
                units is 4 or 5 ? length
                : units is 6 or 7 ? length / 2
                : 0;
            return start + anchor + Size(name, axis) - (size * origin / 2);
        }
    }
}
