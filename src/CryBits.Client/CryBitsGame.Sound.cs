using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.World;
using CryBits.Core.Ids;

namespace CryBits.Client;

/// <summary>What the player hears.</summary>
internal sealed partial class CryBitsGame
{
    private SoundBoard _sound = null!;
    private ClientEventReader _heard = null!;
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

    private void Hear()
    {
        while (_heard.TryRead(out ClientEvent raised))
        {
            _sound.Play(SoundBoard.Cue(raised, _graph.Player.Key));
        }

        TrackGroundItemSounds();

        // Keys answer at once, before the server does. A focused text box keeps them.
        if (_screens.Screen != "Hud" || Interface.GumInterface.HasKeyboardFocus)
        {
            return;
        }

        if (_inputState.WasPressed(InputAction.Mute))
        {
            _screens.ToggleMute();
        }

        if (_inputState.WasPressed(InputAction.Attack))
        {
            _sound.Play("swing");
        }

        if (_inputState.WasPressed(InputAction.Pickup))
        {
            _sound.Play("pickup");
        }
    }

    private void TrackGroundItemSounds()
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
                _sound.PlayAsset(sound);
            }
        }

        _groundSeenReady = true;
        _groundSeen.IntersectWith(present);
    }
}
