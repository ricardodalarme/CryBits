using CryBits.Client.Audio;
using CryBits.Content.Definitions;
using CryBits.Contracts.Events;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Screens.Menus;
using CryBits.Client.World;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;

namespace CryBits.Client.Game;

/// <summary>What the player hears.</summary>
internal sealed partial class CryBitsGame
{
    private SoundBoard _sound = null!;
    private ClientEventReader _heard = null!;
    private readonly StepTracker _steps = new();
    private readonly List<(float Wait, AssetId Sound, EntityKey Subject, WorldPosition At)> _effectSounds = [];
    private readonly HashSet<EntityKey> _groundSeen = [];
    private bool _groundSeenReady;

    private void StartSound()
    {
        var own = Path.Combine(_graph.Game.Root, "audio");
        _sound = new SoundBoard(
            Directory.Exists(own) ? own : Path.Combine(AppContext.BaseDirectory, "audio"),
            _options.Volume,
            id => _graph.Game.TryGetAudio(id, out var bytes) ? bytes : null);
        _heard = _graph.Runtime.Events.Subscribe();
    }

    private void Hear(float elapsed, MapContent? map)
    {
        _sound.SetActive(IsActive);

        EntityKey self = _graph.Player.Key;
        WorldPosition? listener = TryLocalPlayerPosition(self);

        while (_heard.TryRead(out ClientEvent raised))
        {
            if (raised.Kind == ClientEventKind.EventCue)
            {
                if (raised.Subject == self && raised.CueCommand(_graph.Game.Snapshot) is SoundCommand played)
                {
                    _sound.PlayAsset(played.Sound);
                }

                continue;
            }

            if (raised.Kind == ClientEventKind.VisualCue)
            {
                if (_graph.Game.Snapshot.Definitions.VisualEffects.TryGet(raised.Visual, out var effect)
                    && effect.Sound is { } effectSound)
                {
                    _effectSounds.Add((effect.SoundDelayMs / 1000f, effectSound, raised.Subject, raised.At));
                }

                continue;
            }

            if (raised.Kind == ClientEventKind.ReplicaReset)
            {
                _effectSounds.Clear();
            }

            if (raised.Kind == ClientEventKind.Spell)
            {
                HearSpell(raised, self, listener);
                continue;
            }

            string? cue = SoundBoard.Cue(raised, self);
            if (cue is null)
            {
                continue;
            }

            bool varyPitch = cue is "hit" or "hurt" or "kill";
            if (raised.Subject != self && raised.Target != self
                && listener is { } ears
                && _graph.World.TryGet(raised.Subject, out ReplicaEntity? source))
            {
                SpatialAudio.Attenuate(source.Position.World.X, source.Position.World.Y, ears.X, ears.Y, out float volume, out float pan);
                _sound.Play(cue, volume, pan, varyPitch);
            }
            else
            {
                _sound.Play(cue, varyPitch: varyPitch);
            }
        }

        PlayEffectSounds(elapsed, self, listener);

        TrackGroundItemSounds(listener);

        if (_screens.Get<MenusWindow>().Screen == "Hud" && map is not null)
        {
            if (listener is { } at && _steps.Advance(map.Definition.Id, at.X, at.Y)
                && map.Definition.Environment.StepSound is { } stepSound)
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
                elapsed);
        }
        else
        {
            _steps.Reset();
            _sound.Ambient(null, null, 0f, elapsed);
        }

        // Keys answer at once, before the server does.
        if (_screens.Get<MenusWindow>().Screen == "Hud")
        {
            _input.ReadSoundKeys(
                (cue, varyPitch) => _sound.Play(cue, varyPitch: varyPitch),
                asset => _sound.PlayAsset(asset, varyPitch: true));
        }
    }

    private void HearSpell(in ClientEvent raised, EntityKey self, WorldPosition? listener)
    {
        if ((SpellEventKind)raised.Detail != SpellEventKind.Cast
            || !Guid.TryParse(raised.Message, out var id)
            || !_graph.Game.Snapshot.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(id), out var spell)
            || spell.CastSound.IsEmpty)
        {
            return;
        }

        if (raised.Subject != self && listener is { } ears && _graph.World.TryGet(raised.Subject, out ReplicaEntity? source))
        {
            SpatialAudio.Attenuate(source.Position.World.X, source.Position.World.Y, ears.X, ears.Y, out float volume, out float pan);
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
                SpatialAudio.Attenuate(at.X, at.Y, ears.X, ears.Y, out float volume, out float pan);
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

        return _graph.World.TryGet(self, out ReplicaEntity? entity)
            ? entity.Position.World
            : null;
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

            if (definitions.Items.TryGet(ground.Item, out var item)
                && RarityFeedback.DropSound(definitions, item) is { } sound)
            {
                if (listener is { } ears)
                {
                    SpatialAudio.Attenuate(entity.Position.World.X, entity.Position.World.Y, ears.X, ears.Y, out float volume, out float pan);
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
