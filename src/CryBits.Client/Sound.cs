using CryBits.Client.Events;
using CryBits.Core.Ids;
using Microsoft.Xna.Framework.Audio;

namespace CryBits.Client;

/// <summary>Plays the game's <c>.wav</c> files by name, and its music in a loop.</summary>
public sealed class SoundBoard : IDisposable
{
    private const long RepeatMilliseconds = 80;

    private readonly Dictionary<string, SoundEffect> _sounds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _played = new(StringComparer.Ordinal);
    private readonly MusicFade _fade = new();
    private readonly Dictionary<AssetId, SoundEffect?> _tracks = [];
    private readonly Func<AssetId, byte[]?>? _trackBytes;
    private SoundEffect? _defaultTrack;
    private SoundEffectInstance? _music;
    private float _masterVolume;
    private float _musicVolume = 0.5f;
    private float _soundVolume = 1f;

    /// <summary>Loads a folder. A machine without audio stays silent instead of failing.</summary>
    /// <param name="folder">The folder with the <c>.wav</c> files.</param>
    /// <param name="volume">From 0 to 1.</param>
    /// <param name="trackBytes">The <c>.wav</c> bytes of a music asset a map names.</param>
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
            foreach (var file in Directory.GetFiles(folder, "*.wav"))
            {
                using FileStream stream = File.OpenRead(file);
                _sounds[Path.GetFileNameWithoutExtension(file)] = SoundEffect.FromStream(stream);
            }

            _sounds.TryGetValue("music", out _defaultTrack);
            StartTrack();
        }
        catch (NoAudioHardwareException)
        {
            _sounds.Clear();
        }
    }

    /// <summary>Whether everything is silenced.</summary>
    public bool Muted { get; private set; }

    /// <summary>The sound an event makes, or <see langword="null"/>.</summary>
    /// <param name="raised">What happened.</param>
    /// <param name="self">The player's character.</param>
    public static string? Cue(in ClientEvent raised, EntityKey self) => raised.Kind switch
    {
        ClientEventKind.Damage => raised.Target == self ? "hurt" : raised.Subject == self ? "hit" : null,
        ClientEventKind.EntityDied => raised.Subject == self ? "death" : "kill",
        ClientEventKind.LevelUp when raised.Subject == self => "levelup",
        ClientEventKind.Shop when raised.Subject == self => "coin",
        _ => null,
    };

    /// <summary>Plays one sound, if the game has it.</summary>
    public void Play(string? name)
    {
        // Two reports of the same thing in one instant should sound once.
        if (name is null || Muted || !_sounds.TryGetValue(name, out SoundEffect? sound)
            || (_played.TryGetValue(name, out var last) && Environment.TickCount64 - last < RepeatMilliseconds))
        {
            return;
        }

        _played[name] = Environment.TickCount64;
        sound.Play(_masterVolume * _soundVolume, 0, 0);
    }

    /// <summary>Plays a sound asset once, if the game has it.</summary>
    /// <param name="id">The sound asset identity.</param>
    public void PlayAsset(AssetId id)
    {
        if (Muted || id.IsEmpty)
        {
            return;
        }

        var key = "asset:" + id.Value.ToString("D");
        if (_played.TryGetValue(key, out var last) && Environment.TickCount64 - last < RepeatMilliseconds)
        {
            return;
        }

        SoundEffect? sound = Load(id);
        if (sound is null)
        {
            return;
        }

        _played[key] = Environment.TickCount64;
        sound.Play(_masterVolume * _soundVolume, 0, 0);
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
        else if (_music is not null)
        {
            _music.Volume = MusicVolumeNow;
        }
    }

    private float MusicVolumeNow => _masterVolume * _musicVolume * _fade.Level;

    private void StartTrack()
    {
        _music?.Dispose();
        _music = null;
        SoundEffect? track = _fade.Track is { } id ? Load(id) ?? _defaultTrack : _defaultTrack;
        if (track is null)
        {
            return;
        }

        _music = track.CreateInstance();
        _music.IsLooped = true;
        _music.Volume = MusicVolumeNow;
        _music.Play();
        if (Muted)
        {
            _music.Pause();
        }
    }

    private SoundEffect? Load(AssetId id)
    {
        if (_tracks.TryGetValue(id, out SoundEffect? loaded))
        {
            return loaded;
        }

        if (_trackBytes?.Invoke(id) is { } bytes)
        {
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                loaded = SoundEffect.FromStream(stream);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                // A format this platform cannot decode keeps the default track.
                Console.Error.WriteLine($"Music {id.Value:D} cannot be played: {exception.Message}");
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
    public void ApplyVolumes(float master, float music, float sound, bool muted)
    {
        _masterVolume = Math.Clamp(float.IsFinite(master) ? master : 0f, 0f, 1f);
        _musicVolume = Math.Clamp(float.IsFinite(music) ? music : 0f, 0f, 1f);
        _soundVolume = Math.Clamp(float.IsFinite(sound) ? sound : 0f, 0f, 1f);
        if (_music is not null)
        {
            _music.Volume = MusicVolumeNow;
        }

        SetMuted(muted);
    }

    /// <summary>Silences or restores sound and music.</summary>
    public void ToggleMute() => SetMuted(!Muted);

    private void SetMuted(bool muted)
    {
        if (Muted == muted)
        {
            return;
        }

        Muted = muted;
        if (Muted)
        {
            _music?.Pause();
        }
        else
        {
            _music?.Resume();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _music?.Dispose();
        foreach (SoundEffect? track in _tracks.Values)
        {
            track?.Dispose();
        }

        _tracks.Clear();
        foreach (SoundEffect sound in _sounds.Values)
        {
            sound.Dispose();
        }

        _sounds.Clear();
    }
}
