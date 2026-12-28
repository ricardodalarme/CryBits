using CryBits.Client.Game;
using CryBits.Client.Input;

namespace CryBits.Client.Settings;

/// <summary>
/// The client preferences a player can change without restarting: audio levels, interface scale,
/// input bindings, and remembered window positions.
/// </summary>
/// <remarks>
/// The value is immutable and persisted by <see cref="ClientOptionsStore"/>. Every numeric volume is
/// kept in 0..1 and the interface scale preference in <see cref="Display.MinimumInterfaceScale"/> to
/// <see cref="Display.MaximumInterfaceScale"/>.
/// </remarks>
public sealed record ClientOptions
{
    /// <summary>The default master volume.</summary>
    public const float DefaultMasterVolume = 0.7f;

    /// <summary>The default music volume.</summary>
    public const float DefaultMusicVolume = 0.5f;

    /// <summary>The default sound-effect volume.</summary>
    public const float DefaultSoundVolume = 0.8f;

    /// <summary>The ambient volume of a new player.</summary>
    public const float DefaultAmbientVolume = 0.7f;

    /// <summary>The widest minimap zoom preference.</summary>
    public const int MinimumMinimapZoom = 1;

    /// <summary>The closest minimap zoom preference.</summary>
    public const int MaximumMinimapZoom = 4;

    /// <summary>The default minimap zoom preference.</summary>
    public const int DefaultMinimapZoom = 2;

    /// <summary>A silent client with the default bindings and no remembered window positions.</summary>
    public static ClientOptions Default { get; } = new();

    /// <summary>The master volume in 0..1.</summary>
    public float MasterVolume { get; init; } = DefaultMasterVolume;

    /// <summary>The music volume in 0..1, applied on top of the master volume.</summary>
    public float MusicVolume { get; init; } = DefaultMusicVolume;

    /// <summary>The sound-effect volume in 0..1, applied on top of the master volume.</summary>
    public float SoundVolume { get; init; } = DefaultSoundVolume;

    /// <summary>Whether all audio is muted.</summary>
    public bool Mute { get; init; }

    /// <summary>The share of the master volume for the sounds of places and weather.</summary>
    public float AmbientVolume { get; init; } = DefaultAmbientVolume;

    /// <summary>Whether lightning is dimmed to a soft glow that does not flicker.</summary>
    public bool ReduceFlashing { get; init; }

    /// <summary>Whether weather draws fewer particles. It changes nothing a player can see by playing.</summary>
    public bool LessWeather { get; init; }

    /// <summary>Whether chat shows the words the game's language files block, set with <c>/filter</c>.</summary>
    public bool UnfilteredChat { get; init; }

    /// <summary>Whether effects on other characters draw fewer particles.</summary>
    public bool LessEffects { get; init; }

    /// <summary>Whether the screen never shakes.</summary>
    public bool NoScreenShake { get; init; }

    /// <summary>Whether ordinary hits that barely hurt show no number over the target.</summary>
    public bool HideSmallNumbers { get; init; }

    /// <summary>The interface scale preference, from <see cref="Display.MinimumInterfaceScale"/> to <see cref="Display.MaximumInterfaceScale"/>.</summary>
    public int InterfaceScale { get; init; } = Display.MinimumInterfaceScale;

    /// <summary>The minimap zoom preference, from <see cref="MinimumMinimapZoom"/> to <see cref="MaximumMinimapZoom"/>.</summary>
    public int MinimapZoom { get; init; } = DefaultMinimapZoom;

    /// <summary>Whether the corner minimap is drawn round instead of square.</summary>
    public bool MinimapRound { get; init; }

    /// <summary>The input bindings the player uses.</summary>
    public InputActionMap Bindings { get; init; } = InputActionMap.Default;

    /// <summary>The remembered window positions.</summary>
    public WindowLayout Windows { get; init; } = WindowLayout.Empty;

    /// <summary>Returns a copy with every numeric value clamped to its valid range.</summary>
    /// <returns>The clamped options.</returns>
    public ClientOptions Normalized() =>
        this with
        {
            MasterVolume = ClampVolume(MasterVolume, DefaultMasterVolume),
            MusicVolume = ClampVolume(MusicVolume, DefaultMusicVolume),
            SoundVolume = ClampVolume(SoundVolume, DefaultSoundVolume),
            AmbientVolume = ClampVolume(AmbientVolume, DefaultAmbientVolume),
            InterfaceScale = Math.Clamp(InterfaceScale, Display.MinimumInterfaceScale, Display.MaximumInterfaceScale),
            MinimapZoom = Math.Clamp(MinimapZoom, MinimumMinimapZoom, MaximumMinimapZoom),
            Bindings = Bindings ?? InputActionMap.Default,
            Windows = Windows ?? WindowLayout.Empty,
        };

    /// <summary>Clamps a volume and replaces a non-finite value with a fallback.</summary>
    /// <param name="value">The volume to clamp.</param>
    /// <param name="fallback">The value to use when <paramref name="value"/> is not finite.</param>
    /// <returns>The clamped volume in 0..1.</returns>
    public static float ClampVolume(float value, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : fallback;
}
