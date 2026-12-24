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
    private ClientOptionsStore? _optionsStore;
    private ClientOptions _options = ClientOptions.Default;
    private string _settingsMessage = string.Empty;

    /// <summary>The client options currently in effect.</summary>
    public ClientOptions Options => _options;

    /// <summary>Raised after options that affect audio, scale or input bindings change.</summary>
    public event Action<ClientOptions>? OptionsChanged;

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
        ApplyOptions(_options with { MasterVolume = ClientOptions.ClampVolume(volume, _options.MasterVolume) }, messageKey: "ui.settings.saved");

    /// <summary>Changes the music volume share and saves the options.</summary>
    /// <param name="volume">The new share; clamped to 0..1.</param>
    public void SetMusicVolume(float volume) =>
        ApplyOptions(_options with { MusicVolume = ClientOptions.ClampVolume(volume, _options.MusicVolume) }, messageKey: "ui.settings.saved");

    /// <summary>Changes the sound-effect volume share and saves the options.</summary>
    /// <param name="volume">The new share; clamped to 0..1.</param>
    public void SetSoundVolume(float volume) =>
        ApplyOptions(_options with { SoundVolume = ClientOptions.ClampVolume(volume, _options.SoundVolume) }, messageKey: "ui.settings.saved");

    /// <summary>Sets the volume of the sounds of places and weather.</summary>
    public void SetAmbientVolume(float volume) =>
        ApplyOptions(_options with { AmbientVolume = ClientOptions.ClampVolume(volume, _options.AmbientVolume) }, messageKey: "ui.settings.saved");

    /// <summary>Switches lightning between flashes and a soft glow.</summary>
    public void ToggleReduceFlashing() =>
        ApplyOptions(_options with { ReduceFlashing = !_options.ReduceFlashing }, messageKey: "ui.settings.saved");

    /// <summary>Switches weather between all of its particles and a third of them.</summary>
    public void ToggleLessWeather() =>
        ApplyOptions(_options with { LessWeather = !_options.LessWeather }, messageKey: "ui.settings.saved");

    /// <summary>Shows every damage number, or only the ones that matter.</summary>
    public void ToggleSmallNumbers() =>
        ApplyOptions(_options with { HideSmallNumbers = !_options.HideSmallNumbers }, messageKey: "ui.settings.saved");

    /// <summary>Switches all sound off or on.</summary>
    public void ToggleMute() =>
        ApplyOptions(_options with { Mute = !_options.Mute }, messageKey: _options.Mute ? "ui.settings.unmuted" : "ui.settings.muted");

    /// <summary>Cycles the interface scale preference between its minimum and maximum.</summary>
    public void CycleInterfaceScale()
    {
        int next = _options.InterfaceScale >= Display.MaximumInterfaceScale
            ? Display.MinimumInterfaceScale
            : _options.InterfaceScale + 1;
        ApplyOptions(_options with { InterfaceScale = next }, messageKey: "ui.settings.saved");
    }

    /// <summary>Sets the interface scale preference and saves the options.</summary>
    /// <param name="scale">The scale preference; clamped to the supported range.</param>
    public void SetInterfaceScale(int scale) =>
        ApplyOptions(_options with { InterfaceScale = Math.Clamp(scale, Display.MinimumInterfaceScale, Display.MaximumInterfaceScale) }, messageKey: "ui.settings.saved");

    /// <summary>Returns the remembered position of one window for the current player and size.</summary>
    /// <param name="window">The window element name.</param>
    /// <param name="width">The window width in pixels.</param>
    /// <param name="height">The window height in pixels.</param>
    /// <returns>The saved position, or <see langword="null"/> when none was remembered.</returns>
    public WindowPosition? WindowPositionFor(string window, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(window) || width <= 0 || height <= 0)
        {
            return null;
        }

        return _options.Windows.TryGet(window, PlayerKeyText(), width, height, out WindowPosition position)
            ? position
            : null;
    }

    /// <summary>Remembers one window position for the current player and size and saves the options.</summary>
    /// <param name="window">The window element name.</param>
    /// <param name="width">The window width in pixels.</param>
    /// <param name="height">The window height in pixels.</param>
    /// <param name="x">The new horizontal position.</param>
    /// <param name="y">The new vertical position.</param>
    public void RememberWindowPosition(string window, int width, int height, float x, float y)
    {
        if (string.IsNullOrWhiteSpace(window)
            || width <= 0
            || height <= 0
            || !float.IsFinite(x)
            || !float.IsFinite(y))
        {
            return;
        }

        WindowLayout windows = _options.Windows.With(window, PlayerKeyText(), width, height, new WindowPosition(x, y));
        SetOptions(_options with { Windows = windows }, notify: false);
    }

    private string PlayerKeyText() =>
        _player.Key.IsEmpty ? string.Empty : _player.Key.Value.ToString("D");

    private void ApplyOptions(ClientOptions options, string messageKey)
    {
        SetOptions(options, notify: true);
        _settingsMessage = Local(messageKey, string.Empty);
    }

    private void SetOptions(ClientOptions options, bool notify)
    {
        ClientOptions next = options.Normalized();
        _options = next;
        if (_optionsStore is not null)
        {
            try
            {
                _optionsStore.Save(next);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _settingsMessage = Local("ui.settings.save_failed", "Could not save the options file.");
            }
        }

        if (notify)
        {
            OptionsChanged?.Invoke(next);
        }
    }

    private string SettingsStatus()
    {
        if (_settingsMessage.Length > 0)
        {
            return _settingsMessage;
        }

        return Local("ui.settings.hint", "Changes save automatically.");
    }

    internal string Local(string key, string fallback)
    {
        var localizationKey = new LocalizationKey(key);
        return Content.Localization.TryGet(localizationKey, out string? text) ? text : fallback;
    }

    private string Format(string key, string fallback, params object[] arguments)
    {
        var localizationKey = new LocalizationKey(key);
        string format = Content.Localization.TryGet(localizationKey, out string? text) ? text : fallback;
        return string.Format(CultureInfo.InvariantCulture, format, arguments);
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
