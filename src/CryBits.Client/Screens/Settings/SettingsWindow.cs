using CryBits.Client.Game;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Settings;

namespace CryBits.Client.Screens.Settings;

/// <summary>
/// The settings window: volumes, interface scale, flashing, weather and the minimap. Every change is saved.
/// </summary>
public sealed class SettingsWindow(ScreenContext context) : ClientWindow(context)
{
    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Settings;

    private ClientOptions Current => Context.Options.Current;

    /// <summary>Changes the master volume.</summary>
    /// <param name="volume">The new volume; clamped to 0..1.</param>
    public void SetMasterVolume(float volume) =>
        Context.Options.Apply(Current with { MasterVolume = ClientOptions.ClampVolume(volume, Current.MasterVolume) });

    /// <summary>Changes the music volume share.</summary>
    /// <param name="volume">The new share; clamped to 0..1.</param>
    public void SetMusicVolume(float volume) =>
        Context.Options.Apply(Current with { MusicVolume = ClientOptions.ClampVolume(volume, Current.MusicVolume) });

    /// <summary>Changes the sound-effect volume share.</summary>
    /// <param name="volume">The new share; clamped to 0..1.</param>
    public void SetSoundVolume(float volume) =>
        Context.Options.Apply(Current with { SoundVolume = ClientOptions.ClampVolume(volume, Current.SoundVolume) });

    /// <summary>Changes the volume of the sounds of places and weather.</summary>
    /// <param name="volume">The new volume; clamped to 0..1.</param>
    public void SetAmbientVolume(float volume) =>
        Context.Options.Apply(
            Current with
            {
                AmbientVolume = ClientOptions.ClampVolume(volume, Current.AmbientVolume),
            }
        );

    /// <summary>Switches lightning between flashes and a soft glow.</summary>
    public void ToggleReduceFlashing() =>
        Context.Options.Apply(Current with { ReduceFlashing = !Current.ReduceFlashing });

    /// <summary>Switches screen shake on or off.</summary>
    public void ToggleScreenShake() => Context.Options.Apply(Current with { NoScreenShake = !Current.NoScreenShake });

    /// <summary>Switches the effects of others between all of their particles and a third of them.</summary>
    public void ToggleLessEffects() => Context.Options.Apply(Current with { LessEffects = !Current.LessEffects });

    /// <summary>Switches weather between all of its particles and a third of them.</summary>
    public void ToggleLessWeather() => Context.Options.Apply(Current with { LessWeather = !Current.LessWeather });

    /// <summary>Switches all sound off or on.</summary>
    public void ToggleMute() =>
        Context.Options.Apply(
            Current with
            {
                Mute = !Current.Mute,
            },
            Current.Mute ? "ui.settings.unmuted" : "ui.settings.muted"
        );

    /// <summary>Cycles the interface scale between its minimum and maximum.</summary>
    public void CycleInterfaceScale()
    {
        var next =
            Current.InterfaceScale >= Display.MaximumInterfaceScale
                ? Display.MinimumInterfaceScale
                : Current.InterfaceScale + 1;
        Context.Options.Apply(Current with { InterfaceScale = next });
    }

    /// <summary>Sets the interface scale.</summary>
    /// <param name="scale">The preference; clamped to the supported range.</param>
    public void SetInterfaceScale(int scale) =>
        Context.Options.Apply(
            Current with
            {
                InterfaceScale = Math.Clamp(scale, Display.MinimumInterfaceScale, Display.MaximumInterfaceScale),
            }
        );

    /// <inheritdoc />
    public override void ReadAlwaysKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.WasPressed(InputAction.Mute))
        {
            ToggleMute();
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        var texts = Context.Texts;
        bindings.Values["hud.settings_button"] = () => texts.Local("ui.hud.settings_button", "Options (O)");
        bindings.Values["hud.settings_scale"] = () => texts.Local("ui.hud.settings_scale", "Change");
        bindings.Values["hud.settings_mute"] = () => texts.Local("ui.hud.settings_mute", "Sound on/off");
        bindings.Values["hud.settings_flashing"] = () => texts.Local("ui.hud.settings_flashing", "Reduce flashing");
        bindings.Values["hud.settings_weather"] = () => texts.Local("ui.hud.settings_weather", "Less weather");
        bindings.Values["hud.settings_shake"] = () => texts.Local("ui.hud.settings_shake", "Screen shake");
        bindings.Values["hud.settings_effects"] = () => texts.Local("ui.hud.settings_effects", "Effects of others");
        bindings.Values["hud.settings_keys"] = () => texts.Local("ui.hud.settings_keys", "Key bindings");
        bindings.Flags["window.settings"] = () => IsOpen;
        bindings.Values["settings.title"] = () => texts.Local("ui.settings.title", "Settings");
        bindings.Values["settings.status"] = () =>
            Context.Options.Message.Length > 0
                ? Context.Options.Message
                : texts.Local("ui.settings.hint", "Changes save automatically.");
        bindings.Values["settings.volume"] = () =>
            texts.Format("ui.settings.volume", "Master volume: {0}%", Percent(Current.MasterVolume));
        bindings.Values["settings.music"] = () =>
            texts.Format("ui.settings.music", "Music: {0}%", Percent(Current.MusicVolume));
        bindings.Values["settings.sound"] = () =>
            texts.Format("ui.settings.sound", "Sound: {0}%", Percent(Current.SoundVolume));
        bindings.Values["settings.ambient"] = () =>
            texts.Format("ui.settings.ambient", "Ambience: {0}%", Percent(Current.AmbientVolume));
        bindings.Values["settings.scale"] = () =>
            texts.Format("ui.settings.scale", "Interface scale: {0}x", Current.InterfaceScale);
        bindings.Values["settings.minimap_zoom"] = () =>
            texts.Format("ui.settings.minimap_zoom", "Minimap zoom: {0}", Current.MinimapZoom);
        bindings.Values["settings.minimap_shape"] = () =>
            Current.MinimapRound
                ? texts.Local("ui.settings.minimap_round", "Minimap: round")
                : texts.Local("ui.settings.minimap_square", "Minimap: square");
        bindings.Values["settings.mute"] = () =>
            Current.Mute
                ? texts.Local("ui.settings.muted_state", "Muted")
                : texts.Local("ui.settings.sound_on", "Sound on");
        bindings.Values["settings.flashing"] = () =>
            Current.ReduceFlashing
                ? texts.Local("ui.settings.flashing_reduced", "Lightning: soft glow")
                : texts.Local("ui.settings.flashing_full", "Lightning: flashes");
        bindings.Values["settings.shake"] = () =>
            Current.NoScreenShake
                ? texts.Local("ui.settings.shake_off", "Shake: off")
                : texts.Local("ui.settings.shake_on", "Shake: on");
        bindings.Values["settings.effects"] = () =>
            Current.LessEffects
                ? texts.Local("ui.settings.effects_less", "Effects: less")
                : texts.Local("ui.settings.effects_full", "Effects: full");
        bindings.Values["settings.weather"] = () =>
            Current.LessWeather
                ? texts.Local("ui.settings.weather_less", "Weather: less")
                : texts.Local("ui.settings.weather_full", "Weather: full");
        bindings.Actions["rpg.toggle_settings"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_settings"] = () => IsOpen = false;
        bindings.Actions["rpg.settings_volume_down"] = () => SetMasterVolume(Current.MasterVolume - 0.1f);
        bindings.Actions["rpg.settings_volume_up"] = () => SetMasterVolume(Current.MasterVolume + 0.1f);
        bindings.Actions["rpg.settings_music_down"] = () => SetMusicVolume(Current.MusicVolume - 0.1f);
        bindings.Actions["rpg.settings_music_up"] = () => SetMusicVolume(Current.MusicVolume + 0.1f);
        bindings.Actions["rpg.settings_sound_down"] = () => SetSoundVolume(Current.SoundVolume - 0.1f);
        bindings.Actions["rpg.settings_sound_up"] = () => SetSoundVolume(Current.SoundVolume + 0.1f);
        bindings.Actions["rpg.settings_ambient_down"] = () => SetAmbientVolume(Current.AmbientVolume - 0.1f);
        bindings.Actions["rpg.settings_ambient_up"] = () => SetAmbientVolume(Current.AmbientVolume + 0.1f);
        bindings.Actions["rpg.settings_mute"] = ToggleMute;
        bindings.Actions["rpg.settings_flashing"] = ToggleReduceFlashing;
        bindings.Actions["rpg.settings_weather"] = ToggleLessWeather;
        bindings.Actions["rpg.settings_shake"] = ToggleScreenShake;
        bindings.Actions["rpg.settings_effects"] = ToggleLessEffects;
        bindings.Actions["rpg.settings_scale"] = CycleInterfaceScale;
    }

    private static int Percent(float share) => (int)MathF.Round(share * 100f);
}
