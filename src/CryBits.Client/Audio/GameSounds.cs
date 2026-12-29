using CryBits.Client.Dialogues;
using CryBits.Client.Events;
using CryBits.Client.Replication;
using CryBits.Client.Spells;
using CryBits.Client.World;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Client.Audio;

/// <summary>Chooses and plays the music, effects and ambient sound a running game makes.</summary>
internal sealed class GameSounds : IDisposable
{
    private readonly SoundBoard _sound;
    private readonly ClientEventReader _heard;
    private readonly WorldView _world;
    private readonly ReplicaWorld _worldState;
    private readonly Func<ContentSnapshot> _content;
    private readonly Func<ClientEvent, EntityKey, string?> _cue;
    private readonly StepTracker _steps = new();
    private readonly List<(float Wait, AssetId Sound, EntityKey Subject, WorldPosition At)> _effectSounds = [];
    private readonly List<(float Wait, ClientEvent Raised, string Cue)> _blows = [];
    private readonly HashSet<EntityKey> _groundSeen = [];
    private bool _groundSeenReady;

    // What an event put in place of the map's own music; it lasts while the player stays on that map.
    private AssetId? _eventMusic;
    private MapId _musicMap;

    public GameSounds(
        string folder,
        float volume,
        Func<AssetId, byte[]?>? trackBytes,
        ClientEventStream events,
        WorldView world,
        ReplicaWorld worldState,
        Func<ContentSnapshot> content,
        Func<ClientEvent, EntityKey, string?>? cue = null
    )
    {
        _sound = new SoundBoard(folder, volume, trackBytes);
        _heard = events.Subscribe();
        _world = world;
        _worldState = worldState;
        _content = content;
        _cue = cue ?? (static (_, _) => null);
    }

    /// <summary>Changes the master, music, sound and ambient volumes and the mute state.</summary>
    public void ApplyVolumes(float master, float music, float sound, float ambient, bool muted) =>
        _sound.ApplyVolumes(master, music, sound, ambient, muted);

    /// <summary>Plays the interface click.</summary>
    public void Click() => _sound.Play("click");

    /// <summary>Plays a named cue from a key press, before the server answers.</summary>
    public void PlayInputCue(string? cue, bool varyPitch = false) => _sound.Play(cue, varyPitch: varyPitch);

    /// <summary>Plays a sound asset from a key press, before the server answers.</summary>
    public void PlayInputAsset(AssetId asset) => _sound.PlayAsset(asset, varyPitch: true);

    /// <summary>Reads the frame's events, marks and weather and updates the loops.</summary>
    /// <param name="elapsed">Seconds since the last call.</param>
    /// <param name="map">The map the player stands on, or <see langword="null"/> outside the world.</param>
    /// <param name="self">The player's entity.</param>
    /// <param name="listener">Where the player hears from.</param>
    /// <param name="windowActive">Whether the game window has focus.</param>
    /// <param name="playing">Whether the player is in the world.</param>
    public void Update(
        float elapsed,
        MapContent? map,
        EntityKey self,
        WorldPosition? listener,
        bool windowActive,
        bool playing
    )
    {
        _sound.SetActive(windowActive);
        var content = _content();

        while (_heard.TryRead(out var raised))
        {
            if (raised is EventCueRaised eventCue)
            {
                if (eventCue.Subject == self)
                {
                    switch (eventCue.CueCommand(content))
                    {
                        case SoundCommand played:
                            _sound.PlayAsset(played.Sound);
                            break;
                        case MusicCommand music:
                            _eventMusic = music.Music.IsEmpty ? null : music.Music;
                            break;
                    }
                }

                continue;
            }

            if (raised is SoundRaised asked)
            {
                _sound.PlayAsset(asked.Sound);
                continue;
            }

            if (raised is VisualCueRaised visualCue)
            {
                if (visualCue.Swing && visualCue.Subject == self)
                {
                    continue;
                }

                if (
                    content.Definitions.VisualEffects.TryGet(visualCue.Visual, out var effect)
                    && effect.Sound is { } effectSound
                )
                {
                    var due = (effect.SoundDelayMs / 1000f) + (float)_world.HitDelaySeconds(visualCue);
                    _effectSounds.Add((due, effectSound, visualCue.Subject, visualCue.At));
                }

                continue;
            }

            if (raised is ReplicaResetRaised)
            {
                _effectSounds.Clear();
                _blows.Clear();
                _eventMusic = null;
            }

            if (raised is SpellRaised spell)
            {
                HearSpell(spell, self, listener, content);
                continue;
            }

            var cue = _cue(raised, self);
            if (cue is null)
            {
                continue;
            }

            // A marked blow is heard when it lands, not when the swing starts.
            if (_world.HitDelaySeconds(raised) is > 0 and var wait)
            {
                _blows.Add(((float)wait, raised, cue));
                continue;
            }

            PlayCue(raised, cue, self, listener);
        }

        for (var index = 0; index < _blows.Count; index++)
        {
            var (wait, raised, cue) = _blows[index];
            if (wait > elapsed)
            {
                _blows[index] = (wait - elapsed, raised, cue);
                continue;
            }

            _blows.RemoveAt(index--);
            PlayCue(raised, cue, self, listener);
        }

        foreach (var sound in _world.SceneSounds)
        {
            _sound.PlayAsset(sound);
        }

        _world.SceneSounds.Clear();
        PlayMarkSounds(self, listener, map);
        PlayEffectSounds(elapsed, self, listener);
        TrackGroundItemSounds(listener, content);

        if (playing && map is not null)
        {
            if (
                listener is { } at
                && _steps.Advance(map.Definition.Id, at.X, at.Y)
                && map.Definition.Environment.StepSound is { } stepSound
                && !_world.HasOwnSteps(self)
            )
            {
                _sound.PlayAsset(stepSound, volume: 0.55f, varyPitch: true);
            }

            if (_world.TakeThunder() && _world.Weather?.Thunder is { } thunder)
            {
                _sound.PlayAsset(thunder, varyPitch: true, ambientChannel: true);
            }

            _sound.Ambient(
                map.Definition.Environment.AmbientSound,
                _world.Weather?.Sound,
                _world.WeatherAmount,
                elapsed
            );
        }
        else
        {
            _steps.Reset();
            _sound.Ambient(null, null, 0f, elapsed);
        }

        _sound.Music(MusicFor(map), elapsed);
    }

    public void Dispose() => _sound.Dispose();

    private AssetId? MusicFor(MapContent? map)
    {
        var here = map?.Definition.Id ?? default;
        if (here != _musicMap)
        {
            _musicMap = here;
            _eventMusic = null;
        }

        return map is null ? null : _world.SceneMusic ?? _eventMusic ?? map.Definition.Environment.Music;
    }

    private void PlayCue(in ClientEvent raised, string cue, EntityKey self, WorldPosition? listener)
    {
        var varyPitch = cue is "hit" or "hurt" or "kill";
        if (
            raised.Subject != self
            && raised.Target != self
            && listener is { } ears
            && _worldState.TryGet(raised.Subject, out var source)
        )
        {
            SpatialAudio.Attenuate(
                source.Position.World.X,
                source.Position.World.Y,
                ears.X,
                ears.Y,
                out var volume,
                out var pan
            );
            _sound.Play(cue, volume, pan, varyPitch);
        }
        else
        {
            _sound.Play(cue, varyPitch: varyPitch);
        }
    }

    // The sounds marked on animation steps; an empty one is the step sound of the map.
    private void PlayMarkSounds(EntityKey self, WorldPosition? listener, MapContent? map)
    {
        foreach (var mark in _world.MarkSounds)
        {
            if (mark.Wait > 0)
            {
                _effectSounds.Add((mark.Wait, mark.Sound, mark.Subject, mark.At));
                continue;
            }

            var step = mark.Sound.IsEmpty;
            if ((step ? map?.Definition.Environment.StepSound : mark.Sound) is not { } sound)
            {
                continue;
            }

            var volume = step ? 0.55f : 1f;
            if (mark.Subject != self && listener is { } ears)
            {
                SpatialAudio.Attenuate(mark.At.X, mark.At.Y, ears.X, ears.Y, out var far, out var pan);
                _sound.PlayAsset(sound, volume * far, pan, varyPitch: true);
            }
            else
            {
                _sound.PlayAsset(sound, volume, varyPitch: true);
            }
        }

        _world.MarkSounds.Clear();
    }

    private void HearSpell(in SpellRaised raised, EntityKey self, WorldPosition? listener, ContentSnapshot content)
    {
        if (
            raised.Kind != SpellEventKind.Cast
            || !content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(raised.SpellId), out var spell)
            || spell.CastSound.IsEmpty
        )
        {
            return;
        }

        if (raised.Subject != self && listener is { } ears && _worldState.TryGet(raised.Subject, out var source))
        {
            SpatialAudio.Attenuate(
                source.Position.World.X,
                source.Position.World.Y,
                ears.X,
                ears.Y,
                out var volume,
                out var pan
            );
            _sound.PlayAsset(spell.CastSound, volume, pan, varyPitch: true);
        }
        else
        {
            _sound.PlayAsset(spell.CastSound, varyPitch: true);
        }
    }

    private void PlayEffectSounds(float elapsed, EntityKey self, WorldPosition? listener)
    {
        for (var index = _effectSounds.Count - 1; index >= 0; index--)
        {
            var (wait, asset, subject, at) = _effectSounds[index];
            if (wait > elapsed)
            {
                _effectSounds[index] = (wait - elapsed, asset, subject, at);
                continue;
            }

            _effectSounds.RemoveAt(index);
            if (subject != self && listener is { } ears)
            {
                SpatialAudio.Attenuate(at.X, at.Y, ears.X, ears.Y, out var volume, out var pan);
                _sound.PlayAsset(asset, volume, pan, varyPitch: true);
            }
            else
            {
                _sound.PlayAsset(asset, varyPitch: true);
            }
        }
    }

    private void TrackGroundItemSounds(WorldPosition? listener, ContentSnapshot content)
    {
        var present = new HashSet<EntityKey>();
        var definitions = content.Definitions;
        foreach (var entity in _worldState.Entities)
        {
            if (entity.GroundItem is not { } ground)
            {
                continue;
            }

            present.Add(entity.Key);
            if (!_groundSeenReady || !_groundSeen.Add(entity.Key))
            {
                continue;
            }

            if (
                definitions.Items.TryGet(ground.Item, out var item)
                && RarityFeedback.DropSound(definitions, item) is { } sound
            )
            {
                if (listener is { } ears)
                {
                    SpatialAudio.Attenuate(
                        entity.Position.World.X,
                        entity.Position.World.Y,
                        ears.X,
                        ears.Y,
                        out var volume,
                        out var pan
                    );
                    _sound.PlayAsset(sound, volume, pan, varyPitch: true);
                }
                else
                {
                    _sound.PlayAsset(sound, varyPitch: true);
                }
            }
        }

        _groundSeenReady = true;
        _groundSeen.IntersectWith(present);
    }
}
