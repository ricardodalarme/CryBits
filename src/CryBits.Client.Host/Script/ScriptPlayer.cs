using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Host.Script;

/// <summary>What a script looks at and changes apart from the mouse and keyboard.</summary>
public interface IScriptTarget
{
    /// <summary>The centre of a visible widget in window pixels, or <see langword="null"/>.</summary>
    /// <param name="name">The instance name in the screen file.</param>
    /// <param name="index">A row or cell of a list, or <see langword="null"/> for the widget itself.</param>
    Point? Locate(string name, int? index);

    /// <summary>The text a widget shows, or <see langword="null"/> when it is not on screen.</summary>
    /// <param name="name">The instance name.</param>
    string? TextOf(string name);

    /// <summary>The screen on display.</summary>
    string ScreenName { get; }

    /// <summary>Writes the next frame to a PNG.</summary>
    /// <param name="path">The file.</param>
    void Screenshot(string path);

    /// <summary>Resizes the window.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    void Resize(int width, int height);
}

/// <summary>
/// Plays a text file as mouse and keyboard input, so the client can be driven and checked from the command
/// line. The interface and the game read this input exactly as they read the real devices.
/// </summary>
/// <remarks>
/// One command per line, <c>#</c> starts a comment and <c>{id}</c> becomes a number unique to this run:
/// <c>screen Name</c>, <c>expect Widget text</c>, <c>click Widget [index]</c>, <c>hover Widget [index]</c>,
/// <c>type text</c>, <c>key Name</c>, <c>hold Name seconds</c>, <c>wait seconds</c>, <c>size WxH</c>,
/// <c>screenshot file.png</c>, <c>quit</c>.
/// </remarks>
public sealed class ScriptPlayer
{
    private const double PatienceSeconds = 40;

    private static readonly HashSet<string> Commands =
        ["screen", "expect", "click", "hover", "type", "key", "hold", "wait", "size", "screenshot", "quit"];

    private readonly (int Line, string Command, string Argument)[] _lines;
    private int _next;
    private double _spent;
    private int _phase;
    private Point _pointer;
    private bool _pressed;
    private Keys[] _keys = [];

    private ScriptPlayer((int, string, string)[] lines) => _lines = lines;

    /// <summary>Text typed in this frame.</summary>
    public string Typed { get; private set; } = string.Empty;

    /// <summary>The mouse of this frame.</summary>
    public MouseState Mouse => new(
        _pointer.X,
        _pointer.Y,
        0,
        _pressed ? ButtonState.Pressed : ButtonState.Released,
        ButtonState.Released,
        ButtonState.Released,
        ButtonState.Released,
        ButtonState.Released);

    /// <summary>The keyboard of this frame.</summary>
    public KeyboardState Keyboard => new(_keys);

    /// <summary>Whether the script ran <c>quit</c> or failed.</summary>
    public bool Finished { get; private set; }

    /// <summary>Why the script failed, or <see langword="null"/>.</summary>
    public string? Failure { get; private set; }

    /// <summary>Reads a script.</summary>
    /// <param name="text">The file content.</param>
    /// <param name="id">What <c>{id}</c> becomes.</param>
    /// <returns>The player.</returns>
    /// <exception cref="FormatException">A line names no command.</exception>
    public static ScriptPlayer Parse(string text, string id)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = new List<(int, string, string)>();
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            var line = raw.Trim().Replace("{id}", id, StringComparison.Ordinal);
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var space = line.IndexOf(' ', StringComparison.Ordinal);
            var command = space < 0 ? line : line[..space];
            lines.Add(Commands.Contains(command)
                ? (number, command, space < 0 ? string.Empty : line[(space + 1)..].Trim())
                : throw new FormatException($"Script line {number}: unknown command '{command}'."));
        }

        return new ScriptPlayer([.. lines]);
    }

    /// <summary>Advances one frame.</summary>
    /// <param name="seconds">The time the frame took.</param>
    /// <param name="target">The window.</param>
    public void Step(double seconds, IScriptTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        Typed = string.Empty;
        if (Finished)
        {
            return;
        }

        if (_next >= _lines.Length)
        {
            Finished = true;
            return;
        }

        var (line, command, argument) = _lines[_next];
        _spent += seconds;
        try
        {
            if (Run(command, argument, target))
            {
                _next++;
                _spent = 0;
                _phase = 0;
            }
            else if (_spent > PatienceSeconds && command is not ("wait" or "hold"))
            {
                Fail(line, $"'{command} {argument}' did not happen within {PatienceSeconds} seconds.");
            }
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or IndexOutOfRangeException)
        {
            Fail(line, exception.Message);
        }
    }

    private void Fail(int line, string reason)
    {
        Failure = $"Script line {line}: {reason}";
        Finished = true;
    }

    private bool Run(string command, string argument, IScriptTarget target)
    {
        var words = argument.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (command)
        {
            case "screen":
                return target.ScreenName == argument;
            case "expect":
                return target.TextOf(words[0])?.Contains(
                    argument[words[0].Length..].Trim(), StringComparison.OrdinalIgnoreCase) == true;
            case "click":
            case "hover":
                return Point(command == "click", words, target);
            case "type":
                Typed = argument;
                return true;
            case "key":
                // Down for one frame, then up for one, so the next command sees a released keyboard.
                _keys = _phase++ == 0 ? [Enum.Parse<Keys>(argument, ignoreCase: true)] : [];
                return _phase == 2;
            case "hold":
                var held = _spent < Number(words[1]);
                _keys = held ? [.. words[0].Split('+').Select(k => Enum.Parse<Keys>(k, ignoreCase: true))] : [];
                return !held;
            case "wait":
                return _spent >= Number(argument);
            case "size":
                var size = argument.Split('x');
                target.Resize(
                    int.Parse(size[0], CultureInfo.InvariantCulture),
                    int.Parse(size[1], CultureInfo.InvariantCulture));
                return true;
            case "screenshot":
                target.Screenshot(argument);
                return true;
            default:
                Finished = true;
                return true;
        }
    }

    // Move, press and release take a frame each, which is what the interface needs to see a click.
    private bool Point(bool click, string[] words, IScriptTarget target)
    {
        if (_phase == 0)
        {
            int? index = words.Length > 1 ? int.Parse(words[1], CultureInfo.InvariantCulture) : null;
            if (target.Locate(words[0], index) is not { } at)
            {
                return false;
            }

            _pointer = at;
        }

        _phase++;
        _pressed = click && _phase == 2;
        return _phase == (click ? 3 : 2);
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
