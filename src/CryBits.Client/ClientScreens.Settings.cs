using CryBits.Client.Game;
using System.Globalization;
using CryBits.Client.Interface;
using CryBits.Client.Settings;
using CryBits.Content.Localization;

namespace CryBits.Client;

/// <summary>The settings window, remembered window positions, and option persistence.</summary>
public sealed partial class ClientScreens
{
    private bool _settingsOpen;

    /// <summary>The client options currently in effect.</summary>
    public ClientOptions Options => _context.Options.Current;

    private ClientOptions _options => _context.Options.Current;

    /// <summary>Raised after options that affect audio, scale or input bindings change.</summary>
    public event Action<ClientOptions>? OptionsChanged
    {
        add => _context.Options.Changed += value;
        remove => _context.Options.Changed -= value;
    }

    /// <summary>Whether the settings window is open.</summary>
    public bool SettingsOpen
    {
        get => _settingsOpen;
        set
        {
            if (_settingsOpen != value)
            {
                _settingsOpen = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>The master volume in 0..1.</summary>
    public float MasterVolume => _options.MasterVolume;

    /// <summary>The music volume share in 0..1.</summary>
    public float MusicVolume => _options.MusicVolume;

    /// <summary>The sound-effect volume share in 0..1.</summary>
    public float SoundVolume => _options.SoundVolume;

    /// <summary>The interface scale preference, from 1 to 2.</summary>
    public int InterfaceScale => _options.InterfaceScale;

    /// <summary>Whether all audio is muted.</summary>
    public bool Mute => _options.Mute;

    /// <summary>Changes the master volume and saves the options.</summary>
    /// <param name="volume">The new volume; clamped to 0..1.</param>
    public void SetMasterVolume(float volume) =>
        _context.Options.Apply(_options with { MasterVolume = ClientOptions.ClampVolume(volume, _options.MasterVolume) }, "ui.settings.saved");

    /// <summary>Changes the music volume share and saves the options.</summary>
    /// <param name="volume">The new share; clamped to 0..1.</param>
    public void SetMusicVolume(float volume) =>
        _context.Options.Apply(_options with { MusicVolume = ClientOptions.ClampVolume(volume, _options.MusicVolume) }, "ui.settings.saved");

    /// <summary>Changes the sound-effect volume share and saves the options.</summary>
    /// <param name="volume">The new share; clamped to 0..1.</param>
    public void SetSoundVolume(float volume) =>
        _context.Options.Apply(_options with { SoundVolume = ClientOptions.ClampVolume(volume, _options.SoundVolume) }, "ui.settings.saved");

    /// <summary>Sets the volume of the sounds of places and weather.</summary>
    public void SetAmbientVolume(float volume) =>
        _context.Options.Apply(_options with { AmbientVolume = ClientOptions.ClampVolume(volume, _options.AmbientVolume) }, "ui.settings.saved");

    /// <summary>Switches lightning between flashes and a soft glow.</summary>
    public void ToggleReduceFlashing() =>
        _context.Options.Apply(_options with { ReduceFlashing = !_options.ReduceFlashing }, "ui.settings.saved");

    /// <summary>Switches weather between all of its particles and a third of them.</summary>
    public void ToggleLessWeather() =>
        _context.Options.Apply(_options with { LessWeather = !_options.LessWeather }, "ui.settings.saved");

    /// <summary>Shows every damage number, or only the ones that matter.</summary>
    public void ToggleSmallNumbers() =>
        _context.Options.Apply(_options with { HideSmallNumbers = !_options.HideSmallNumbers }, "ui.settings.saved");

    /// <summary>Switches all sound off or on.</summary>
    public void ToggleMute() =>
        _context.Options.Apply(_options with { Mute = !_options.Mute }, _options.Mute ? "ui.settings.unmuted" : "ui.settings.muted");

    /// <summary>Cycles the interface scale preference between its minimum and maximum.</summary>
    public void CycleInterfaceScale()
    {
        int next = _options.InterfaceScale >= Display.MaximumInterfaceScale
            ? Display.MinimumInterfaceScale
            : _options.InterfaceScale + 1;
        _context.Options.Apply(_options with { InterfaceScale = next });
    }

    /// <summary>Sets the interface scale preference and saves the options.</summary>
    /// <param name="scale">The scale preference; clamped to the supported range.</param>
    public void SetInterfaceScale(int scale) =>
        _context.Options.Apply(_options with { InterfaceScale = Math.Clamp(scale, Display.MinimumInterfaceScale, Display.MaximumInterfaceScale) }, "ui.settings.saved");

    private string SettingsStatus()
    {
        if (_context.Options.Message.Length > 0)
        {
            return _context.Options.Message;
        }

        return Local("ui.settings.hint", "Changes save automatically.");
    }

    private void BindSettings(InterfaceBindings b)
    {
        b.Flags["window.settings"] = () => SettingsOpen;
        b.Values["settings.title"] = () => Local("ui.settings.title", "Settings");
        b.Values["settings.status"] = SettingsStatus;
        b.Values["settings.volume"] = () => Format(
            "ui.settings.volume",
            "Master volume: {0}%",
            (int)MathF.Round(_options.MasterVolume * 100f));
        b.Values["settings.music"] = () => Format(
            "ui.settings.music",
            "Music: {0}%",
            (int)MathF.Round(_options.MusicVolume * 100f));
        b.Values["settings.sound"] = () => Format(
            "ui.settings.sound",
            "Sound: {0}%",
            (int)MathF.Round(_options.SoundVolume * 100f));
        b.Values["settings.scale"] = () => Format(
            "ui.settings.scale",
            "Interface scale: {0}x",
            _options.InterfaceScale);
        b.Values["settings.mute"] = () => _options.Mute
            ? Local("ui.settings.muted_state", "Muted")
            : Local("ui.settings.sound_on", "Sound on");
        b.Actions["rpg.toggle_settings"] = () => SettingsOpen = !SettingsOpen;
        b.Actions["rpg.close_settings"] = () => SettingsOpen = false;
        b.Actions["rpg.settings_volume_down"] = () => SetMasterVolume(_options.MasterVolume - 0.1f);
        b.Actions["rpg.settings_volume_up"] = () => SetMasterVolume(_options.MasterVolume + 0.1f);
        b.Actions["rpg.settings_music_down"] = () => SetMusicVolume(_options.MusicVolume - 0.1f);
        b.Actions["rpg.settings_music_up"] = () => SetMusicVolume(_options.MusicVolume + 0.1f);
        b.Actions["rpg.settings_sound_down"] = () => SetSoundVolume(_options.SoundVolume - 0.1f);
        b.Actions["rpg.settings_sound_up"] = () => SetSoundVolume(_options.SoundVolume + 0.1f);
        b.Actions["rpg.settings_mute"] = ToggleMute;
        b.Values["settings.ambient"] = () => Format(
            "ui.settings.ambient",
            "Ambience: {0}%",
            (int)MathF.Round(_options.AmbientVolume * 100f));
        b.Values["settings.flashing"] = () => _options.ReduceFlashing
            ? Local("ui.settings.flashing_reduced", "Lightning: soft glow")
            : Local("ui.settings.flashing_full", "Lightning: flashes");
        b.Values["settings.weather"] = () => _options.LessWeather
            ? Local("ui.settings.weather_less", "Weather: less")
            : Local("ui.settings.weather_full", "Weather: full");
        b.Actions["rpg.settings_ambient_down"] = () => SetAmbientVolume(_options.AmbientVolume - 0.1f);
        b.Actions["rpg.settings_ambient_up"] = () => SetAmbientVolume(_options.AmbientVolume + 0.1f);
        b.Actions["rpg.settings_flashing"] = ToggleReduceFlashing;
        b.Actions["rpg.settings_weather"] = ToggleLessWeather;
        b.Actions["rpg.settings_scale"] = CycleInterfaceScale;
        b.Actions["rpg.open_key_bindings"] = () => KeyBindingsOpen = true;
    }
}
