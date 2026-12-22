using CryBits.Client.Runtime.Events;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Host;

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
            _options.Volume);
        _heard = _graph.Runtime.Events.Subscribe();
    }

    private void Hear(KeyboardState keyboard)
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

        bool Pressed(Keys key) => keyboard.IsKeyDown(key) && _previous.IsKeyUp(key);
        if (Pressed(Keys.M))
        {
            _sound.ToggleMute();
        }

        if (Pressed(Keys.Space))
        {
            _sound.Play("swing");
        }

        if (Pressed(Keys.F))
        {
            _sound.Play("pickup");
        }
    }
}
