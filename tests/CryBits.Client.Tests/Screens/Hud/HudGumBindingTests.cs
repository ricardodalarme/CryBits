using System.Text.Json;
using CryBits.Client.Party;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Screens.KeyBindings;
using CryBits.Client.Screens.Settings;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Client.Trade;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Hud;

/// <summary>Headless checks that the Gum HUD contains and binds the new windows.</summary>
public sealed class HudGumBindingTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Hud_contains_party_trade_settings_and_key_binding_windows()
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui", "Screens", "Hud.gusj"))
        );
        var instances = document
            .RootElement.GetProperty("Instances")
            .EnumerateArray()
            .ToDictionary(instance => instance.GetProperty("Name").GetString()!, StringComparer.Ordinal);
        var bound = Variables(document);

        foreach (var window in new[] { "PartyWindow", "TradeWindow", "SettingsWindow", "KeyBindingsWindow" })
        {
            Assert.True(instances.ContainsKey(window), window);
            Assert.Equal("Container", instances[window].GetProperty("BaseType").GetString());
            Assert.True(instances.ContainsKey(window + "Back"), window + "Back");
            Assert.True(instances.ContainsKey(window + "Title"), window + "Title");
            Assert.True(instances.ContainsKey(window + "Close"), window + "Close");
            Assert.True(bound.TryGetValue(window + ".VisibleName", out var flag), window + ".VisibleName");
            Assert.StartsWith("window.", flag, StringComparison.Ordinal);
            Assert.True(bound.ContainsKey(window + "Close.ActionName"), window + "Close.ActionName");
        }

        Assert.Equal(PartyWindow.PartyMembersList, bound["PartyMembers.ListName"]);
        Assert.Equal(PartyWindow.PartyNearbyList, bound["PartyNearby.ListName"]);
        Assert.Equal(TradeWindow.TradeInventoryList, bound["TradeInventory.ListName"]);
        Assert.Equal(TradeWindow.TradeYourOffersList, bound["TradeYourOffers.ListName"]);
        Assert.Equal(TradeWindow.TradeTheirOffersList, bound["TradeTheirOffers.ListName"]);
        Assert.Equal(TradeWindow.TradeNearbyList, bound["TradeNearby.ListName"]);
        Assert.Equal(KeyBindingsWindow.KeyBindingsList, bound["KeyBindingsActions.ListName"]);
        Assert.Contains("party", bound["PartyButton.ActionName"], StringComparison.Ordinal);
        Assert.Contains("trade", bound["TradeButton.ActionName"], StringComparison.Ordinal);
        Assert.Contains("settings", bound["SettingsButton.ActionName"], StringComparison.Ordinal);
        Assert.False(instances.ContainsKey("KeyBindingsButton"), "the key screen is reached from Options only");
        Assert.Equal("rpg.open_key_bindings", bound["SettingsOpenKeysButton.ActionName"]);

        Assert.Equal("hud.help", bound["Help.ValueName"]);
    }

    [Fact]
    public void The_hud_lists_a_bar_for_every_vital_of_the_game()
    {
        var basic = ClientContentFixture.ItemSnapshot();
        VitalDefinition[] vitals =
        [
            .. new[] { "stamina", "hunger" }.Select(
                (key, index) =>
                    new VitalDefinition
                    {
                        Id = new ContentId<VitalDefinition>(
                            Guid.Parse($"93000000-0000-4000-8000-00000000000{index + 1}")
                        ),
                        Key = key,
                        Name = new LocalizationKey($"vital.{key}.name"),
                        Maximum = 100,
                        StartingAmount = 100,
                    }
            ),
        ];
        var content = new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            basic.Definitions with
            {
                Vitals = new DefinitionCatalog<VitalDefinition>(vitals),
            },
            basic.Maps,
            basic.Assets,
            basic.Rules,
            basic.Localization
        );
        var world = new ReplicaWorld();
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer { Key = Local, Name = "Hero" },
            () => content,
            new ClientOptionsStore(
                Path.Combine(Directory.CreateTempSubdirectory("crybits-hud-vitals-").FullName, "user-options.txt")
            )
        );
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui", "Screens", "Hud.gusj"))
        );

        var rows = screens.Bindings.Lists[Variables(document)["VitalBars.ListName"]]();

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.NotNull(row.Bar));
    }

    [Fact]
    public void Every_new_hud_binding_resolves_and_toggles_headlessly()
    {
        var world = new ReplicaWorld();
        var runtime = new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty));
        var optionsPath = Path.Combine(
            Directory.CreateTempSubdirectory("crybits-hud-bindings-").FullName,
            "user-options.txt"
        );
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            runtime,
            world,
            new ClientUiLocalPlayer { Key = Local, Name = "Hero" },
            ClientContentFixture.ItemSnapshot,
            new ClientOptionsStore(optionsPath)
        );

        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui", "Screens", "Hud.gusj"))
        );
        foreach (
            var variable in document.RootElement.GetProperty("States")[0].GetProperty("Variables").EnumerateArray()
        )
        {
            var name = variable.GetProperty("Name").GetString()!;
            var dot = name.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0)
            {
                continue;
            }

            var kind = name[(dot + 1)..];
            if (kind is not ("ValueName" or "ActionName" or "VisibleName" or "ListName"))
            {
                continue;
            }

            var value = variable.TryGetProperty("ValueAsString", out var stringValue)
                ? stringValue.GetString() ?? string.Empty
                : string.Empty;
            Assert.True(screens.Bindings.Knows(kind, value), $"{name} = {value} is not a known {kind}");
        }

        foreach (var prefix in new[] { "party", "trade", "settings", "key_bindings" })
        {
            Assert.True(screens.Bindings.Actions.ContainsKey("rpg.toggle_" + prefix), prefix);
            screens.Bindings.Actions["rpg.toggle_" + prefix]();
        }

        Assert.True(screens.Get<PartyWindow>().IsOpen);
        Assert.True(screens.State<TradeState>().IsOpen);
        Assert.True(screens.Get<SettingsWindow>().IsOpen);
        Assert.True(screens.Get<KeyBindingsWindow>().IsOpen);
        Assert.True(screens.Bindings.Flags["window.party"]());
        Assert.True(screens.Bindings.Flags["window.trade"]());
        Assert.True(screens.Bindings.Flags["window.settings"]());
        Assert.True(screens.Bindings.Flags["window.key_bindings"]());

        foreach (
            var key in new[]
            {
                "party.title",
                "party.status",
                "party.members_title",
                "party.nearby_title",
                "trade.title",
                "trade.status",
                "trade.nearby_title",
                "trade.bag_title",
                "trade.your_title",
                "trade.their_title",
                "settings.title",
                "settings.status",
                "settings.volume",
                "settings.music",
                "settings.sound",
                "settings.scale",
                "settings.mute",
                "keybindings.title",
                "keybindings.status",
                "keybindings.page",
            }
        )
        {
            Assert.True(screens.Bindings.Knows("ValueName", key), key);
            Assert.False(string.IsNullOrWhiteSpace(screens.Bindings.Values[key]()), key);
        }

        foreach (
            var list in new[]
            {
                PartyWindow.PartyMembersList,
                PartyWindow.PartyNearbyList,
                TradeWindow.TradeInventoryList,
                TradeWindow.TradeYourOffersList,
                TradeWindow.TradeTheirOffersList,
                TradeWindow.TradeNearbyList,
                KeyBindingsWindow.KeyBindingsList,
            }
        )
        {
            Assert.True(screens.Bindings.Knows("ListName", list), list);
            Assert.NotEmpty(screens.Bindings.Lists[list]());
        }

        screens.Bindings.Actions["rpg.close_party"]();
        screens.Bindings.Actions["rpg.close_trade"]();
        screens.Bindings.Actions["rpg.close_settings"]();
        screens.Bindings.Actions["rpg.close_key_bindings"]();
        Assert.False(
            screens.Get<PartyWindow>().IsOpen
                || screens.State<TradeState>().IsOpen
                || screens.Get<SettingsWindow>().IsOpen
                || screens.Get<KeyBindingsWindow>().IsOpen
        );
    }

    private static Dictionary<string, string> Variables(JsonDocument document)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var variable in document.RootElement.GetProperty("States")[0].GetProperty("Variables").EnumerateArray()
        )
        {
            var name = variable.GetProperty("Name").GetString();
            if (name is null)
            {
                continue;
            }

            var value =
                variable.TryGetProperty("ValueAsString", out var stringValue) ? stringValue.GetString() ?? string.Empty
                : variable.TryGetProperty("ValueAsFloat", out var floatValue)
                    ? floatValue.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture)
                : variable.TryGetProperty("ValueAsInt", out var intValue)
                    ? intValue.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)
                : string.Empty;
            values[name] = value;
        }

        return values;
    }
}
