using CryBits.Client;
using CryBits.Client.Events;
using CryBits.Client.Game;
using CryBits.Client.Input;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Hud;
using CryBits.Client.Screens.KeyBindings;
using CryBits.Client.Screens.Party;
using CryBits.Client.Screens.Settings;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Screens.Trade;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Settings;

/// <summary>Settings, key bindings, window positions and their options file.</summary>
public sealed class SettingsScreensTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly EntityKey Other = new(Guid.Parse("33333333-3333-4333-8333-333333333333"));

    [Fact]
    public void Saved_keys_gain_the_bindings_added_since_without_taking_any_in_use()
    {
        ClientOptions old = ClientOptionsStore.Parse(
            """
            [bindings]
            TargetNext = Tab
            Interact = X
            Hotbar1 = F1
            """);

        Assert.Equal("R, GamepadB", Text(old, InputAction.TargetAlly));
        Assert.Equal("GamepadStickRight", Text(old, InputAction.TargetClear));
        Assert.Equal("X", Text(old, InputAction.Interact));
        Assert.Equal("F1, GamepadRightStickUp", Text(old, InputAction.Hotbar1));

        static string Text(ClientOptions options, InputAction action) =>
            string.Join(", ", options.Bindings[action].ToArray().Select(static b => b.Control.ToBindingName()));
    }

    [Fact]
    public void Settings_actions_change_values_persist_and_notify()
    {
        using var fixture = new OfflineScreens();
        ScreenList screens = fixture.Screens;
        var notified = new List<ClientOptions>();
        screens.Preferences.Changed += notified.Add;

        Assert.False(screens.Get<SettingsWindow>().IsOpen);
        screens.Bindings.Actions["rpg.toggle_settings"]();
        Assert.True(screens.Get<SettingsWindow>().IsOpen);
        Assert.True(screens.Bindings.Flags["window.settings"]());
        Assert.Contains("70%", screens.Bindings.Values["settings.volume"](), StringComparison.Ordinal);
        Assert.Contains("50%", screens.Bindings.Values["settings.music"](), StringComparison.Ordinal);
        Assert.Contains("80%", screens.Bindings.Values["settings.sound"](), StringComparison.Ordinal);
        Assert.Contains("1x", screens.Bindings.Values["settings.scale"](), StringComparison.Ordinal);

        screens.Bindings.Actions["rpg.settings_volume_down"]();
        screens.Bindings.Actions["rpg.settings_music_up"]();
        screens.Bindings.Actions["rpg.settings_sound_down"]();
        screens.Bindings.Actions["rpg.settings_scale"]();
        screens.Bindings.Actions["rpg.settings_mute"]();

        Assert.Equal(0.6f, screens.Preferences.Current.MasterVolume, 3);
        Assert.Equal(0.6f, screens.Preferences.Current.MusicVolume, 3);
        Assert.Equal(0.7f, screens.Preferences.Current.SoundVolume, 3);
        Assert.Equal(2, screens.Preferences.Current.InterfaceScale);
        Assert.True(screens.Preferences.Current.Mute);
        Assert.Equal("Muted", screens.Bindings.Values["settings.mute"]());
        Assert.Contains("60%", screens.Bindings.Values["settings.volume"](), StringComparison.Ordinal);
        Assert.Contains("2x", screens.Bindings.Values["settings.scale"](), StringComparison.Ordinal);
        Assert.Equal(5, notified.Count);

        ClientOptions saved = fixture.Store.Load();
        Assert.Equal(0.6f, saved.MasterVolume, 3);
        Assert.Equal(0.6f, saved.MusicVolume, 3);
        Assert.Equal(0.7f, saved.SoundVolume, 3);
        Assert.Equal(2, saved.InterfaceScale);
        Assert.True(saved.Mute);

        screens.Bindings.Actions["rpg.settings_scale"]();
        Assert.Equal(1, screens.Preferences.Current.InterfaceScale);
        screens.Bindings.Actions["rpg.settings_mute"]();
        Assert.False(screens.Preferences.Current.Mute);
        Assert.Equal("Sound on", screens.Bindings.Values["settings.mute"]());
        screens.Bindings.Actions["rpg.close_settings"]();
        Assert.False(screens.Get<SettingsWindow>().IsOpen);

        screens.Bindings.Actions["rpg.open_key_bindings"]();
        Assert.True(screens.Get<KeyBindingsWindow>().IsOpen);
    }

    [Fact]
    public void Atmosphere_settings_actions_toggle_persist_and_notify()
    {
        using var fixture = new OfflineScreens();
        ScreenList screens = fixture.Screens;
        var notified = new List<ClientOptions>();
        screens.Preferences.Changed += notified.Add;

        Assert.Contains("70%", screens.Bindings.Values["settings.ambient"](), StringComparison.Ordinal);
        Assert.Equal("Lightning: flashes", screens.Bindings.Values["settings.flashing"]());
        Assert.Equal("Weather: full", screens.Bindings.Values["settings.weather"]());

        screens.Bindings.Actions["rpg.settings_ambient_down"]();
        screens.Bindings.Actions["rpg.settings_flashing"]();
        screens.Bindings.Actions["rpg.settings_weather"]();

        Assert.Contains("60%", screens.Bindings.Values["settings.ambient"](), StringComparison.Ordinal);
        Assert.Equal("Lightning: soft glow", screens.Bindings.Values["settings.flashing"]());
        Assert.Equal("Weather: less", screens.Bindings.Values["settings.weather"]());
        Assert.Equal(3, notified.Count);

        ClientOptions saved = fixture.Store.Load();
        Assert.Equal(0.6f, saved.AmbientVolume, 3);
        Assert.True(saved.ReduceFlashing);
        Assert.True(saved.LessWeather);

        screens.Bindings.Actions["rpg.settings_ambient_up"]();
        screens.Bindings.Actions["rpg.settings_flashing"]();
        screens.Bindings.Actions["rpg.settings_weather"]();

        Assert.Contains("70%", screens.Bindings.Values["settings.ambient"](), StringComparison.Ordinal);
        Assert.Equal("Lightning: flashes", screens.Bindings.Values["settings.flashing"]());
        Assert.Equal("Weather: full", screens.Bindings.Values["settings.weather"]());
    }

    [Fact]
    public void Hud_clock_updates_live_when_time_changes()
    {
        using var fixture = new OfflineScreens();
        ScreenList screens = fixture.Screens;

        long before = screens.Bindings.Version;
        screens.Get<HudWindow>().TellTime(8 * 60 + 5);
        long afterFirst = screens.Bindings.Version;
        Assert.True(afterFirst > before);

        // Repeating the same minute does not churn bindings.
        screens.Get<HudWindow>().TellTime(8 * 60 + 5);
        Assert.Equal(afterFirst, screens.Bindings.Version);

        // Advancing a minute notifies bindings immediately.
        screens.Get<HudWindow>().TellTime(8 * 60 + 6);
        Assert.True(screens.Bindings.Version > afterFirst);
    }

    [Fact]
    public void Key_bindings_capture_rebind_reset_and_save_in_binding_file_format()
    {
        using var fixture = new OfflineScreens();
        ScreenList screens = fixture.Screens;
        int changes = 0;
        screens.Preferences.Changed += _ => changes++;

        Assert.False(screens.Get<KeyBindingsWindow>().IsOpen);
        screens.Bindings.Actions["rpg.toggle_key_bindings"]();
        Assert.True(screens.Get<KeyBindingsWindow>().IsOpen);
        Assert.True(screens.Bindings.Flags["window.key_bindings"]());
        Assert.Equal(4, screens.Get<KeyBindingsWindow>().BindingPageCount);
        Assert.Equal(10, screens.Bindings.Lists[KeyBindingsWindow.KeyBindingsList]().Count);
        Assert.Equal("P", screens.Get<KeyBindingsWindow>().BindingText(InputAction.Party));
        Assert.Equal("T", screens.Get<KeyBindingsWindow>().BindingText(InputAction.Trade));

        Assert.True(screens.Get<KeyBindingsWindow>().BeginBinding(InputAction.Party));
        Assert.True(screens.Get<KeyBindingsWindow>().BindingWaiting);
        Assert.True(screens.Bindings.Flags["keybindings.waiting"]());
        Assert.Contains("Party", screens.Bindings.Values["keybindings.status"](), StringComparison.Ordinal);
        Assert.False(screens.Get<PartyWindow>().InviteToParty(Local));

        Assert.True(screens.Get<KeyBindingsWindow>().CaptureBinding(InputControl.G));
        Assert.False(screens.Get<KeyBindingsWindow>().BindingWaiting);
        Assert.Equal(1, changes);
        Assert.Equal("G", screens.Get<KeyBindingsWindow>().BindingText(InputAction.Party));
        Assert.Contains("G", screens.Bindings.Values["keybindings.status"](), StringComparison.Ordinal);
        Assert.Contains("now G", screens.Bindings.Values["keybindings.status"](), StringComparison.Ordinal);

        Assert.True(screens.Get<KeyBindingsWindow>().BeginBinding(InputAction.Trade));
        Assert.True(screens.Get<KeyBindingsWindow>().CaptureBinding(InputControl.GamepadY));
        Assert.Equal("GamepadY", screens.Get<KeyBindingsWindow>().BindingText(InputAction.Trade));

        ClientOptions saved = fixture.Store.Load();
        Assert.Equal(InputControl.G, saved.Bindings[InputAction.Party][0].Control);
        Assert.Equal(InputControl.GamepadY, saved.Bindings[InputAction.Trade][0].Control);
        Assert.Equal(saved.Bindings.ToText(), InputActionMap.Parse(saved.Bindings.ToText()).ToText());

        Assert.True(screens.Get<KeyBindingsWindow>().BeginBinding(InputAction.Attack));
        Assert.True(screens.Get<KeyBindingsWindow>().CancelBindingsCapture());
        Assert.False(screens.Get<KeyBindingsWindow>().BindingWaiting);
        Assert.Contains("cancelled", screens.Bindings.Values["keybindings.status"](), StringComparison.Ordinal);
        Assert.False(screens.Get<KeyBindingsWindow>().CancelBindingsCapture());

        screens.Bindings.Actions["rpg.key_bindings_next"]();
        Assert.Equal(1, screens.Get<KeyBindingsWindow>().BindingPage);
        screens.Bindings.Actions["rpg.key_bindings_prev"]();
        Assert.Equal(0, screens.Get<KeyBindingsWindow>().BindingPage);
        screens.Bindings.Actions["rpg.key_bindings_prev"]();
        Assert.Equal(3, screens.Get<KeyBindingsWindow>().BindingPage);
        Assert.Equal(5, screens.Bindings.Lists[KeyBindingsWindow.KeyBindingsList]().Count);
        Assert.Contains("4/4", screens.Bindings.Values["keybindings.page"](), StringComparison.Ordinal);

        screens.Bindings.Actions["rpg.key_bindings_reset"]();
        Assert.Equal("P", screens.Get<KeyBindingsWindow>().BindingText(InputAction.Party));
        Assert.Equal("T", screens.Get<KeyBindingsWindow>().BindingText(InputAction.Trade));
        Assert.Equal(InputControl.P, fixture.Store.Load().Bindings[InputAction.Party][0].Control);
        Assert.Equal(InputControl.T, fixture.Store.Load().Bindings[InputAction.Trade][0].Control);
        Assert.Equal(3, changes);
        screens.Bindings.Actions["rpg.close_key_bindings"]();
        Assert.False(screens.Get<KeyBindingsWindow>().IsOpen);
    }

    [Fact]
    public void Window_positions_are_remembered_per_player_and_window_size()
    {
        using var fixture = new OfflineScreens();
        ScreenList screens = fixture.Screens;

        Assert.Null(screens.Preferences.WindowPositionFor("PartyWindow", 1280, 720));
        screens.Preferences.RememberWindowPosition("PartyWindow", 1280, 720, 120, 80);
        screens.Preferences.RememberWindowPosition("PartyWindow", 1920, 1080, 260, 140);
        screens.Preferences.RememberWindowPosition("TradeWindow", 1280, 720, 40, 50);

        Assert.Equal(new WindowPosition(120, 80), screens.Preferences.WindowPositionFor("PartyWindow", 1280, 720));
        Assert.Equal(new WindowPosition(260, 140), screens.Preferences.WindowPositionFor("PartyWindow", 1920, 1080));
        Assert.Equal(new WindowPosition(40, 50), screens.Preferences.WindowPositionFor("TradeWindow", 1280, 720));
        Assert.Null(screens.Preferences.WindowPositionFor("SettingsWindow", 1280, 720));

        fixture.Player.Key = Other;
        Assert.Null(screens.Preferences.WindowPositionFor("PartyWindow", 1280, 720));
        screens.Preferences.RememberWindowPosition("PartyWindow", 1280, 720, 10, 20);
        Assert.Equal(new WindowPosition(10, 20), screens.Preferences.WindowPositionFor("PartyWindow", 1280, 720));

        ClientOptions saved = fixture.Store.Load();
        Assert.Equal(4, saved.Windows.Count);
        Assert.True(saved.Windows.TryGet("PartyWindow", Local.Value.ToString("D"), 1280, 720, out WindowPosition first));
        Assert.Equal(new WindowPosition(120, 80), first);
        Assert.True(saved.Windows.TryGet("PartyWindow", Other.Value.ToString("D"), 1280, 720, out WindowPosition second));
        Assert.Equal(new WindowPosition(10, 20), second);

        string[] lines = saved.Windows.Entries().Select(static entry => WindowLayoutText.Format(entry)).ToArray();
        Assert.Equal(4, lines.Length);
        Assert.True(WindowLayoutText.TryParse(lines[0], out WindowLayoutEntry parsed));
        Assert.Equal(new WindowPosition(first.X, first.Y), parsed.Position);

        using var reloadedLocal = new OfflineScreens(saved, Local);
        Assert.Equal(new WindowPosition(120, 80), reloadedLocal.Screens.Preferences.WindowPositionFor("PartyWindow", 1280, 720));
        Assert.Equal(new WindowPosition(40, 50), reloadedLocal.Screens.Preferences.WindowPositionFor("TradeWindow", 1280, 720));
        using var reloadedOther = new OfflineScreens(saved, Other);
        Assert.Equal(new WindowPosition(10, 20), reloadedOther.Screens.Preferences.WindowPositionFor("PartyWindow", 1280, 720));
        Assert.Null(reloadedOther.Screens.Preferences.WindowPositionFor("TradeWindow", 1280, 720));
    }

    [Fact]
    public void Options_store_round_trips_every_section_and_recovers_from_malformed_lines()
    {
        DirectoryInfo dir = Directory.CreateTempSubdirectory("crybits-options-");
        try
        {
            string path = Path.Combine(dir.FullName, "nested", "client-options.txt");
            var store = new ClientOptionsStore(path);
            ClientOptions options = new ClientOptions
            {
                MasterVolume = 0.25f,
                MusicVolume = 0.5f,
                SoundVolume = 0.75f,
                Mute = true,
                InterfaceScale = 2,
                Bindings = InputActionMap.Default
                    .ReplaceBinding(InputAction.Party, InputControl.Z)
                    .ReplaceBinding(InputAction.Trade, InputControl.GamepadY),
                Windows = WindowLayout.Empty
                    .With("PartyWindow", "player-a", 1280, 720, new WindowPosition(15.5f, -8.25f))
                    .With("KeyBindingsWindow", "player-b", 1920, 1080, new WindowPosition(300f, 40f)),
            };
            store.Save(options);
            Assert.True(File.Exists(path));

            string text = File.ReadAllText(path);
            Assert.Contains("[bindings]", text, StringComparison.Ordinal);
            Assert.Contains("[windows]", text, StringComparison.Ordinal);
            Assert.Contains("Party = Z", text, StringComparison.Ordinal);
            Assert.Contains("Trade = GamepadY", text, StringComparison.Ordinal);

            ClientOptions loaded = store.Load();
            Assert.Equal(0.25f, loaded.MasterVolume, 3);
            Assert.Equal(0.5f, loaded.MusicVolume, 3);
            Assert.Equal(0.75f, loaded.SoundVolume, 3);
            Assert.True(loaded.Mute);
            Assert.Equal(2, loaded.InterfaceScale);
            Assert.Equal(loaded.Bindings.ToText(), options.Bindings.ToText());
            Assert.Equal(2, loaded.Windows.Count);
            Assert.True(loaded.Windows.TryGet("PartyWindow", "player-a", 1280, 720, out WindowPosition partyPosition));
            Assert.Equal(new WindowPosition(15.5f, -8.25f), partyPosition);

            ClientOptions malformed = ClientOptionsStore.Parse(
                """
                volume = not-a-number
                music = 2.5
                interface_scale = 99
                [bindings]
                not an action = Q
                [windows]
                broken line
                """);
            Assert.Equal(ClientOptions.DefaultMasterVolume, malformed.MasterVolume);
            Assert.Equal(1f, malformed.MusicVolume);
            Assert.Equal(Display.MaximumInterfaceScale, malformed.InterfaceScale);
            Assert.Equal(InputActionMap.Default.ToText(), malformed.Bindings.ToText());
            Assert.Equal(0, malformed.Windows.Count);

            Assert.Equal(
                ClientOptions.Default.MasterVolume,
                ClientOptions.Default.Normalized().MasterVolume);
            Assert.Equal(1f, (ClientOptions.Default with { MasterVolume = 5f }).Normalized().MasterVolume);

            var missing = new ClientOptionsStore(Path.Combine(dir.FullName, "missing.txt"));
            Assert.Equal(ClientOptions.Default.MasterVolume, missing.Load().MasterVolume);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private sealed class OfflineScreens : IDisposable
    {
        private readonly DirectoryInfo _directory;

        public OfflineScreens(ClientOptions? initial = null, EntityKey? playerKey = null)
        {
            _directory = Directory.CreateTempSubdirectory("crybits-settings-");
            Store = new ClientOptionsStore(Path.Combine(_directory.FullName, "user-options.txt"));
            if (initial is not null)
            {
                Store.Save(initial);
            }

            Player = new ClientUiLocalPlayer { Key = playerKey ?? Local, Name = "Hero" };
            var world = new ReplicaWorld();
            var runtime = new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty));
            Screens = new ScreenList(
                HostTestKit.Session(HostTestKit.OnlineOptions()),
                runtime,
                world,
                Player,
                () => CryBits.Client.Tests.ClientContentFixture.ItemSnapshot(),
                Store);
        }

        public ClientOptionsStore Store { get; }

        public ClientUiLocalPlayer Player { get; }

        public ScreenList Screens { get; }

        public void Dispose()
        {
            try
            {
                _directory.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
