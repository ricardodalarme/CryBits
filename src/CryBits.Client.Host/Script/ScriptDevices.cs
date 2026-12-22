using Gum.Input;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using GumKeys = Gum.Forms.Input.Keys;

namespace CryBits.Client.Host.Script;

/// <summary>Gum's cursor, fed by a script instead of the mouse.</summary>
internal sealed class ScriptCursor(GameWindow window, ScriptPlayer script) : Cursor(window)
{
    protected override MouseState GetMouseState() => script.Mouse;
}

/// <summary>Gum's keyboard, fed by a script.</summary>
internal sealed class ScriptKeyboard(ScriptPlayer script) : IInputReceiverKeyboard
{
    private KeyboardState _previous;
    private KeyboardState _current;
    private string _typed = string.Empty;

    public bool IsShiftDown => _current.IsKeyDown(Keys.LeftShift);

    public bool IsCtrlDown => _current.IsKeyDown(Keys.LeftControl);

    public bool IsAltDown => _current.IsKeyDown(Keys.LeftAlt);

    public bool IsCommandDown => false;

    public TimeSpan RepeatDelay { get; set; } = TimeSpan.FromSeconds(0.5);

    public TimeSpan RepeatRate { get; set; } = TimeSpan.FromSeconds(0.05);

    public IEnumerable<GumKeys> KeysTyped =>
        _current.GetPressedKeys().Where(_previous.IsKeyUp).Select(static key => (GumKeys)(int)key);

    public bool SupportsInlineKeyboard => false;

    public void Activity(double currentTime)
    {
        _previous = _current;
        _current = script.Keyboard;
        _typed = script.Typed;
    }

    public string GetStringTyped() => _typed;

    public bool KeyDown(GumKeys key) => _current.IsKeyDown((Keys)(int)key);

    public bool KeyPushed(GumKeys key) => KeyDown(key) && _previous.IsKeyUp((Keys)(int)key);

    public bool KeyReleased(GumKeys key) => !KeyDown(key) && _previous.IsKeyDown((Keys)(int)key);

    public bool KeyTyped(GumKeys key) => KeyPushed(key);

    public void ShowKeyboard()
    {
    }

    public void HideKeyboard()
    {
    }
}
