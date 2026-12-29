using CryBits.Client.Bank;
using CryBits.Client.Combat;
using CryBits.Client.Crafting;
using CryBits.Client.Events;
using CryBits.Client.Progression;
using CryBits.Client.Settings;
using CryBits.Client.Shops;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using Microsoft.Xna.Framework.Audio;

namespace CryBits.Client.Audio;

/// <summary>Plays the game's <c>.wav</c> and <c>.ogg</c> files by name, sound assets, music, and ambient/weather loops.</summary>
public sealed class SoundBoard : IDisposable
{
    private const long RepeatMilliseconds = 80;

    private readonly Dictionary<string, SoundEffect> _sounds = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, long> _played = [with(StringComparer.Ordinal)];
    private readonly MusicFade _fade = new();
    private readonly MusicFade _ambientFade = new();
    private readonly MusicFade _weatherFade = new();
    private readonly Dictionary<AssetId, SoundEffect?> _tracks = [];
    private readonly Func<AssetId, byte[]?>? _trackBytes;
    private byte[]? _defaultOggTrack;
    private readonly SoundEffect? _defaultTrack;
    private SoundEffectInstance? _music;
    private SoundEffectInstance? _ambient;
    private SoundEffectInstance? _weather;
    private float _masterVolume;
    private float _musicVolume = ClientOptions.DefaultMusicVolume;
    private float _soundVolume = ClientOptions.DefaultSoundVolume;
    private float _weatherAmount;
    private uint _pitchStep;

    /// <summary>Loads a folder. A machine without audio stays silent instead of failing.</summary>
    /// <param name="folder">The folder with the <c>.wav</c> and <c>.ogg</c> files.</param>
    /// <param name="volume">From 0 to 1.</param>
    /// <param name="trackBytes">The bytes of a music or sound asset a map or definition names.</param>
    public SoundBoard(string folder, float volume, Func<AssetId, byte[]?>? trackBytes = null)
    {
        _trackBytes = trackBytes;
        _masterVolume = Math.Clamp(volume, 0, 1);
        if (!Directory.Exists(folder))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(folder).Where(IsSound).Order(StringComparer.Ordinal))
            {
                LoadFile(file);
            }

            _sounds.TryGetValue("music", out _defaultTrack);
            StartTrack();
        }
        catch (NoAudioHardwareException)
        {
            _sounds.Clear();
        }
    }

    /// <summary>Whether the music is playing now.</summary>
    public bool IsMusicPlaying => _music?.State == SoundState.Playing;

    /// <summary>Whether everything is silenced.</summary>
    public bool Muted { get; private set; }

    /// <summary>Whether the game window is active; audio quiets while inactive.</summary>
    public bool IsWindowActive { get; private set; } = true;

    /// <summary>The current ambient volume share in 0..1.</summary>
    public float AmbientVolume { get; private set; } = ClientOptions.DefaultAmbientVolume;

    /// <summary>The music asset currently active, or <see langword="null"/> for the default track.</summary>
    public AssetId? ActiveMusic => _fade.Track;

    /// <summary>The map ambient sound currently active, or <see langword="null"/> for silence.</summary>
    public AssetId? ActiveAmbient => _ambientFade.Track;

    /// <summary>The weather sound currently active, or <see langword="null"/> for silence.</summary>
    public AssetId? ActiveWeatherSound => _weatherFade.Track;

    private bool Silenced => Muted || !IsWindowActive;

    /// <summary>The sound an event makes, or <see langword="null"/>.</summary>
    /// <param name="raised">What happened.</param>
    /// <param name="self">The player's character.</param>
    public static string? Cue(in ClientEvent raised, EntityKey self) =>
        raised switch
        {
            // Its own player heard the swing on the key press.
            SwungRaised when raised.Subject != self => "swing",
            DamageRaised damage when damage.Target != self && damage.Subject != self => null,
            DamageRaised damage => damage.Outcome switch
            {
                HitOutcome.Miss or HitOutcome.Dodge => "miss",
                HitOutcome.Block => "block",
                HitOutcome.Absorbed => "shield",
                HitOutcome.Immune => "immune",
                HitOutcome.Heal => "heal",
                _ => damage.Target == self ? "hurt" : "hit",
            },
            EntityDiedRaised => raised.Subject == self ? "death" : "kill",
            LevelUpRaised when raised.Subject == self => "levelup",
            ShopRaised when raised.Subject == self => "coin",
            BankShownRaised when raised.Subject == self => "pickup",
            CraftedRaised when raised.Subject == self => "pickup",
            RecipeLearnedRaised when raised.Subject == self => "levelup",
            GatheredRaised when raised.Subject == self => "pickup",
            ProfessionLevelRaised when raised.Subject == self => "levelup",
            _ => null,
        };

    /// <summary>Plays one sound, if the game has it.</summary>
    /// <param name="name">The sound file name without extension.</param>
    /// <param name="volume">Per-play volume multiplier in 0..1.</param>
    /// <param name="pan">Stereo pan from -1 (left) to 1 (right).</param>
    /// <param name="varyPitch">Whether to apply a small pitch variation.</param>
    public void Play(string? name, float volume = 1f, float pan = 0f, bool varyPitch = false)
    {
        // Two reports of the same thing in one instant should sound once.
        if (
            name is null
            || Silenced
            || volume <= 0f
            || !_sounds.TryGetValue(name, out var sound)
            || (_played.TryGetValue(name, out var last) && Environment.TickCount64 - last < RepeatMilliseconds)
        )
        {
            return;
        }

        _played[name] = Environment.TickCount64;
        PlayOneShot(sound, _masterVolume * _soundVolume * Math.Clamp(volume, 0f, 1f), pan, varyPitch);
    }

    /// <summary>Plays a sound asset once, if the game has it.</summary>
    /// <param name="id">The sound asset identity.</param>
    /// <param name="volume">Per-play volume multiplier in 0..1.</param>
    /// <param name="pan">Stereo pan from -1 (left) to 1 (right).</param>
    /// <param name="varyPitch">Whether to apply a small pitch variation.</param>
    /// <param name="ambientChannel">When <see langword="true"/>, scales by ambient volume instead of effect volume.</param>
    public void PlayAsset(
        AssetId id,
        float volume = 1f,
        float pan = 0f,
        bool varyPitch = false,
        bool ambientChannel = false
    )
    {
        if (Silenced || id.IsEmpty || volume <= 0f)
        {
            return;
        }

        var key = "asset:" + id.Value.ToString("D");
        if (_played.TryGetValue(key, out var last) && Environment.TickCount64 - last < RepeatMilliseconds)
        {
            return;
        }

        var sound = Load(id);
        if (sound is null)
        {
            return;
        }

        _played[key] = Environment.TickCount64;
        var channel = ambientChannel ? AmbientVolume : _soundVolume;
        PlayOneShot(sound, _masterVolume * channel * Math.Clamp(volume, 0f, 1f), pan, varyPitch);
    }

    /// <summary>Fades towards the music of a map.</summary>
    /// <param name="track">The map's music, or <see langword="null"/> for the game's <c>music.wav</c>.</param>
    /// <param name="elapsed">Seconds since the last call.</param>
    public void Music(AssetId? track, float elapsed)
    {
        _fade.Want(track);
        if (_fade.Advance(elapsed))
        {
            StartTrack();
        }
        else
        {
            _music?.Volume = MusicVolumeNow;
        }
    }

    /// <summary>Fades the map ambient loop and weather sound loop smoothly.</summary>
    /// <param name="mapAmbient">The map's ambient sound, or <see langword="null"/> for none.</param>
    /// <param name="weatherSound">The active weather's looping sound, or <see langword="null"/> for none.</param>
    /// <param name="weatherAmount">How much weather is present (0..1); scales the weather loop.</param>
    /// <param name="elapsed">Seconds since the last call.</param>
    public void Ambient(AssetId? mapAmbient, AssetId? weatherSound, float weatherAmount, float elapsed)
    {
        _weatherAmount = Math.Clamp(float.IsFinite(weatherAmount) ? weatherAmount : 0f, 0f, 1f);

        _ambientFade.Want(mapAmbient);
        if (_ambientFade.Advance(elapsed))
        {
            StartLoop(ref _ambient, _ambientFade.Track, AmbientVolumeNow);
        }
        else
        {
            _ambient?.Volume = AmbientVolumeNow;
        }

        var wantedWeather = _weatherAmount > 0f ? weatherSound : null;
        _weatherFade.Want(wantedWeather);
        if (_weatherFade.Advance(elapsed))
        {
            StartLoop(ref _weather, _weatherFade.Track, WeatherVolumeNow);
        }
        else
        {
            _weather?.Volume = WeatherVolumeNow;
        }
    }

    private float MusicVolumeNow => _masterVolume * _musicVolume * _fade.Level;

    private float AmbientVolumeNow => _masterVolume * AmbientVolume * _ambientFade.Level;

    private float WeatherVolumeNow => _masterVolume * AmbientVolume * _weatherFade.Level * _weatherAmount;

    private void StartTrack()
    {
        _music?.Dispose();
        _music = null;
        try
        {
            _music = Loop(_fade.Track) ?? DefaultLoop();
            Start(_music, MusicVolumeNow);
        }
        catch (NoAudioHardwareException)
        {
            _music?.Dispose();
            _music = null;
        }
    }

    private void StartLoop(ref SoundEffectInstance? instance, AssetId? id, float volume)
    {
        instance?.Dispose();
        instance = null;
        try
        {
            instance = Loop(id);
            Start(instance, volume);
        }
        catch (NoAudioHardwareException)
        {
            instance?.Dispose();
            instance = null;
        }
    }

    private SoundEffectInstance? Loop(AssetId? id)
    {
        if (id is not { IsEmpty: false } asset)
        {
            return null;
        }

        if (_trackBytes?.Invoke(asset) is { } bytes && OggSound.Matches(bytes))
        {
            try
            {
                return OggSound.Stream(bytes);
            }
            catch (Exception exception) when (IsUnplayable(exception))
            {
                Report(asset, exception);
                return null;
            }
        }

        return Looped(Load(asset));
    }

    private SoundEffectInstance? DefaultLoop()
    {
        if (_defaultOggTrack is { } bytes)
        {
            try
            {
                return OggSound.Stream(bytes);
            }
            catch (Exception exception) when (IsUnplayable(exception) && exception is not NoAudioHardwareException)
            {
                // Damaged past its header: report it once and go without.
                _defaultOggTrack = null;
                Console.Error.WriteLine($"Audio file music.ogg cannot be played: {exception.Message}");
            }
        }

        return Looped(_defaultTrack);
    }

    private static SoundEffectInstance? Looped(SoundEffect? sound)
    {
        var instance = sound?.CreateInstance();
        instance?.IsLooped = true;

        return instance;
    }

    private void Start(SoundEffectInstance? instance, float volume)
    {
        if (instance is null)
        {
            return;
        }

        instance.Volume = volume;
        instance.Play();
        if (Silenced)
        {
            instance.Pause();
        }
    }

    // One bad file is reported and skipped; the others still play.
    private void LoadFile(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        try
        {
            var bytes = File.ReadAllBytes(file);
            if (name == "music" && OggSound.Matches(bytes))
            {
                using var probe = new OggSound(bytes);
                _defaultOggTrack = bytes;
                return;
            }

            var sound = Decode(bytes);
            if (_sounds.Remove(name, out var replaced))
            {
                replaced.Dispose();
            }

            _sounds[name] = sound;
        }
        catch (Exception exception) when (IsUnplayable(exception) && exception is not NoAudioHardwareException)
        {
            Console.Error.WriteLine($"Audio file {Path.GetFileName(file)} cannot be played: {exception.Message}");
        }
    }

    private static bool IsSound(string file) =>
        file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
        || file.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase);

    private static SoundEffect Decode(byte[] bytes)
    {
        if (OggSound.Matches(bytes))
        {
            return OggSound.Decode(bytes);
        }

        using var stream = new MemoryStream(bytes, writable: false);
        return SoundEffect.FromStream(stream);
    }

    private static bool IsUnplayable(Exception exception) =>
        exception
            is ArgumentException
                or InvalidOperationException
                or InvalidDataException
                or NotSupportedException
                or NoAudioHardwareException;

    // A format this platform cannot decode keeps the game running silently.
    private static void Report(AssetId id, Exception exception) =>
        Console.Error.WriteLine($"Audio {id.Value:D} cannot be played: {exception.Message}");

    private void PlayOneShot(SoundEffect sound, float volume, float pan, bool varyPitch)
    {
        var clampedVolume = Math.Clamp(volume, 0f, 1f);
        if (clampedVolume <= 0f)
        {
            return;
        }

        var pitch = varyPitch ? SpatialAudio.PitchVariation(++_pitchStep) : 0f;
        var clampedPan = Math.Clamp(float.IsFinite(pan) ? pan : 0f, -1f, 1f);
        try
        {
            sound.Play(clampedVolume, pitch, clampedPan);
        }
        catch (NoAudioHardwareException)
        {
            // A machine whose audio device disappeared stays silent instead of crashing.
        }
    }

    private SoundEffect? Load(AssetId id)
    {
        if (_tracks.TryGetValue(id, out var loaded))
        {
            return loaded;
        }

        if (_trackBytes?.Invoke(id) is { } bytes)
        {
            try
            {
                loaded = Decode(bytes);
            }
            catch (Exception exception) when (IsUnplayable(exception))
            {
                Report(id, exception);
            }
        }

        _tracks[id] = loaded;
        return loaded;
    }

    /// <summary>Changes the master, music and sound volumes and the mute state.</summary>
    /// <param name="master">The master volume in 0..1.</param>
    /// <param name="music">The music share in 0..1.</param>
    /// <param name="sound">The sound-effect share in 0..1.</param>
    /// <param name="muted">Whether all sound is muted.</param>
    public void ApplyVolumes(float master, float music, float sound, bool muted) =>
        ApplyVolumes(master, music, sound, AmbientVolume, muted);

    /// <summary>Changes the master, music, sound and ambient volumes and the mute state.</summary>
    /// <param name="master">The master volume in 0..1.</param>
    /// <param name="music">The music share in 0..1.</param>
    /// <param name="sound">The sound-effect share in 0..1.</param>
    /// <param name="ambient">The ambient/weather share in 0..1.</param>
    /// <param name="muted">Whether all sound is muted.</param>
    public void ApplyVolumes(float master, float music, float sound, float ambient, bool muted)
    {
        _masterVolume = Math.Clamp(float.IsFinite(master) ? master : 0f, 0f, 1f);
        _musicVolume = Math.Clamp(float.IsFinite(music) ? music : 0f, 0f, 1f);
        _soundVolume = Math.Clamp(float.IsFinite(sound) ? sound : 0f, 0f, 1f);
        AmbientVolume = Math.Clamp(float.IsFinite(ambient) ? ambient : 0f, 0f, 1f);
        RefreshLoopVolumes();
        SetMuted(muted);
    }

    /// <summary>Quiets audio when the game window loses focus and restores it when active.</summary>
    /// <param name="active">Whether the game window is currently active.</param>
    public void SetActive(bool active)
    {
        if (IsWindowActive == active)
        {
            return;
        }

        var wasSilenced = Silenced;
        IsWindowActive = active;
        UpdateLoopPlayback(wasSilenced);
    }

    /// <summary>Silences or restores sound and music.</summary>
    public void ToggleMute() => SetMuted(!Muted);

    private void SetMuted(bool muted)
    {
        if (Muted == muted)
        {
            return;
        }

        var wasSilenced = Silenced;
        Muted = muted;
        UpdateLoopPlayback(wasSilenced);
    }

    private void UpdateLoopPlayback(bool wasSilenced)
    {
        var nowSilenced = Silenced;
        if (wasSilenced == nowSilenced)
        {
            return;
        }

        if (nowSilenced)
        {
            _music?.Pause();
            _ambient?.Pause();
            _weather?.Pause();
        }
        else
        {
            _music?.Resume();
            _ambient?.Resume();
            _weather?.Resume();
        }
    }

    private void RefreshLoopVolumes()
    {
        _music?.Volume = MusicVolumeNow;

        _ambient?.Volume = AmbientVolumeNow;

        _weather?.Volume = WeatherVolumeNow;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _music?.Dispose();
        _ambient?.Dispose();
        _weather?.Dispose();
        foreach (var track in _tracks.Values)
        {
            track?.Dispose();
        }

        _tracks.Clear();
        foreach (var sound in _sounds.Values)
        {
            sound.Dispose();
        }

        _sounds.Clear();
    }
}
