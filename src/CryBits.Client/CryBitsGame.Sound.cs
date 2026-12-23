using CryBits.Client.Events;
using CryBits.Client.Input;

namespace CryBits.Client;

/// <summary>What the player hears.</summary>
internal sealed partial class CryBitsGame
{
    private SoundBoard _sound = null!;
    private ClientEventReader _heard = null!;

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
}
