using System.Diagnostics.CodeAnalysis;
using CryBits.Client.Audio;
using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Client.World;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Client.Game;

/// <summary>What the player hears.</summary>
internal sealed partial class CryBitsGame
{
    [SuppressMessage(
        "Usage",
        "CA2213:Disposable fields should be disposed",
        Justification = "Disposed in CryBitsGame.UnloadContent."
    )]
    private SoundBoard _sound = null!;
    private ClientEventReader _heard = null!;
    private readonly StepTracker _steps = new();
    private readonly List<(float Wait, AssetId Sound, EntityKey Subject, WorldPosition At)> _effectSounds = [];
    private readonly List<(float Wait, ClientEvent Raised, string Cue)> _blows = [];
    private readonly HashSet<EntityKey> _groundSeen = [];
    private bool _groundSeenReady;

    // What an event put in place of the map's own music; it lasts while the player stays on that map.
    private AssetId? _eventMusic;
    private MapId _musicMap;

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

    private void StartSound()
    {
        var own = Path.Combine(_graph.Game.Root, "audio");
        _sound = new SoundBoard(
            Directory.Exists(own) ? own : Path.Combine(AppContext.BaseDirectory, "audio"),
            _options.Volume,
            id => _graph.Game.TryGetAudio(id, out var bytes) ? bytes : null
        );
        _heard = _graph.Runtime.Events.Subscribe();
    }

    private void Hear(float elapsed, MapContent? map)
    {
        _sound.SetActive(IsActive);

        var self = _graph.Player.Key;
        var listener = TryLocalPlayerPosition(self);

        while (_heard.TryRead(out var raised))
        {
            if (raised is EventCueRaised eventCue)
            {
                if (eventCue.Subject == self)
                {
                    switch (eventCue.CueCommand(_graph.Game.Snapshot))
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
                    _graph.Game.Snapshot.Definitions.VisualEffects.TryGet(visualCue.Visual, out var effect)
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
                HearSpell(spell, self, listener);
                continue;
            }

            var cue = SoundBoard.Cue(raised, self);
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

        TrackGroundItemSounds(listener);

        if (_screens.Screen == ClientScreen.Hud && map is not null)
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

        // Keys answer at once, before the server does.
        if (_screens.Screen == ClientScreen.Hud)
        {
            _input.ReadSoundKeys(
                (cue, varyPitch) => _sound.Play(cue, varyPitch: varyPitch),
                asset => _sound.PlayAsset(asset, varyPitch: true),
                visual => _world.ShowSwing(_graph.Player.Key, visual)
            );
        }
    }

    private void PlayCue(in ClientEvent raised, string cue, EntityKey self, WorldPosition? listener)
    {
        var varyPitch = cue is "hit" or "hurt" or "kill";
        if (
            raised.Subject != self
            && raised.Target != self
            && listener is { } ears
            && _graph.World.TryGet(raised.Subject, out var source)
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

    private void HearSpell(in SpellRaised raised, EntityKey self, WorldPosition? listener)
    {
        if (
            raised.Kind != SpellEventKind.Cast
            || !_graph.Game.Snapshot.Definitions.Spells.TryGet(
                new ContentId<SpellDefinition>(raised.SpellId),
                out var spell
            )
            || spell.CastSound.IsEmpty
        )
        {
            return;
        }

        if (raised.Subject != self && listener is { } ears && _graph.World.TryGet(raised.Subject, out var source))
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

    private WorldPosition? TryLocalPlayerPosition(EntityKey self)
    {
        if (_graph.Runtime.Prediction is { } prediction)
        {
            return prediction.RenderWorldPosition;
        }

        return _graph.World.TryGet(self, out var entity) ? entity.Position.World : null;
    }

    private void TrackGroundItemSounds(WorldPosition? listener)
    {
        var present = new HashSet<EntityKey>();
        var definitions = _graph.Game.Snapshot.Definitions;
        foreach (var entity in _graph.World.Entities)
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
