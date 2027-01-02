using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Script;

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
/// <c>screen Name</c>, <c>expect Widget text</c>, <c>click Widget [index]</c>, <c>rightclick x,y</c>, <c>hover Widget [index]</c>,
/// <c>type text</c>, <c>key Name</c>, <c>hold Name seconds</c>, <c>wait seconds</c>, <c>size WxH</c>,
/// <c>screenshot file.png</c>, <c>drag from to</c>, <c>quit</c>. A target is a widget name, <c>name:index</c>
/// for a row or cell, or <c>x,y</c> in window pixels. An agent feeds the same commands one at a time to an
/// <see cref="Interactive"/> player, which stays open after its last command and after a failure.
/// </remarks>
public sealed class ScriptPlayer
{
    private const double PatienceSeconds = 40;
    private const double PointerPatienceSeconds = 5;

    private static readonly HashSet<string> Commands =
    [
        "screen",
        "expect",
        "click",
        "rightclick",
        "hover",
        "type",
        "key",
        "hold",
        "wait",
        "size",
        "screenshot",
        "drag",
        "quit",
    ];

    private readonly List<(int Line, string Command, string Argument)> _lines;
    private bool _interactive;
    private Point _dragTo;
    private int _next;
    private double _spent;
    private int _phase;
    private Point _pointer;
    private bool _pressed;
    private bool _secondary;
    private Keys[] _keys = [];

    private ScriptPlayer(List<(int, string, string)> lines)
    {
        _lines = lines;
    }

    /// <summary>Whether every command given so far has ended.</summary>
    public bool Idle => _next >= _lines.Count;

    /// <summary>A player that waits for commands from <see cref="Add"/>.</summary>
    public static ScriptPlayer Interactive() => new([]) { _interactive = true };

    /// <summary>Queues one more command.</summary>
    /// <param name="line">The command line.</param>
    /// <exception cref="FormatException">The line names no command.</exception>
    public void Add(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        Failure = null;
        _lines.Add(Read(line.Trim(), _lines.Count + 1));
    }

    /// <summary>Text typed in this frame.</summary>
    public string Typed { get; private set; } = string.Empty;

    /// <summary>The mouse of this frame.</summary>
    public MouseState Mouse =>
        new(
            _pointer.X,
            _pointer.Y,
            0,
            _pressed && !_secondary ? ButtonState.Pressed : ButtonState.Released,
            ButtonState.Released,
            _pressed && _secondary ? ButtonState.Pressed : ButtonState.Released,
            ButtonState.Released,
            ButtonState.Released
        );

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

            lines.Add(Read(line, number));
        }

        return new ScriptPlayer(lines);
    }

    private static (int, string, string) Read(string line, int number)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);
        var command = space < 0 ? line : line[..space];
        return Commands.Contains(command)
            ? (number, command, space < 0 ? string.Empty : line[(space + 1)..].Trim())
            : throw new FormatException($"Script line {number}: unknown command '{command}'.");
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

        if (_next >= _lines.Count)
        {
            Finished = !_interactive;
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
            else if (command is not ("wait" or "hold") && _spent > Patience(command))
            {
                Fail(line, $"'{command} {argument}' did not happen within {Patience(command)} seconds.");
            }
        }
        catch (Exception exception)
            when (exception is FormatException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            Fail(line, exception.Message);
        }
    }

    private double Patience(string command) =>
        _interactive && command is "click" or "rightclick" or "hover" or "drag"
            ? PointerPatienceSeconds
            : PatienceSeconds;

    private void Fail(int line, string reason)
    {
        Failure = $"Script line {line}: {reason}";
        if (!_interactive)
        {
            Finished = true;
            return;
        }

        // The agent looks again and decides; the rest of its steps no longer make sense.
        _next = _lines.Count;
        _spent = 0;
        _phase = 0;
        _pressed = false;
        _keys = [];
    }

    private bool Run(string command, string argument, IScriptTarget target)
    {
        var words = argument.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (command)
        {
            case "screen":
                return target.ScreenName == argument;
            case "expect":
                return target
                        .TextOf(words[0])
                        ?.Contains(argument[words[0].Length..].Trim(), StringComparison.OrdinalIgnoreCase) == true;
            case "click":
            case "rightclick":
            case "hover":
                _secondary = command == "rightclick";
                return Point(command != "hover", words, target);
            case "drag":
                return Drag(words, target);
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
                    int.Parse(size[1], CultureInfo.InvariantCulture)
                );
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
            var name = words.Length > 1 ? $"{words[0]}:{words[1]}" : words[0];
            if (Resolve(name, target) is not { } at)
            {
                return false;
            }

            _pointer = at;
        }

        _phase++;
        _pressed = click && _phase == 2;
        return _phase == (click ? 3 : 2);
    }

    // Move, press, two held moves so the drag starts, then release.
    private bool Drag(string[] words, IScriptTarget target)
    {
        if (_phase == 0)
        {
            if (words.Length != 2)
            {
                throw new FormatException("'drag' needs two targets.");
            }

            if (Resolve(words[0], target) is not { } from || Resolve(words[1], target) is not { } to)
            {
                return false;
            }

            _pointer = from;
            _dragTo = to;
        }

        _phase++;
        _pressed = _phase is >= 2 and <= 4;
        if (_phase == 3)
        {
            _pointer = new Point((_pointer.X + _dragTo.X) / 2, (_pointer.Y + _dragTo.Y) / 2);
        }
        else if (_phase == 4)
        {
            _pointer = _dragTo;
        }

        return _phase == 6;
    }

    private static Point? Resolve(string name, IScriptTarget target)
    {
        var comma = name.IndexOf(',', StringComparison.Ordinal);
        if (comma >= 0)
        {
            return new Point(
                int.Parse(name[..comma], CultureInfo.InvariantCulture),
                int.Parse(name[(comma + 1)..], CultureInfo.InvariantCulture)
            );
        }

        var colon = name.IndexOf(':', StringComparison.Ordinal);
        return colon < 0
            ? target.Locate(name, null)
            : target.Locate(name[..colon], int.Parse(name[(colon + 1)..], CultureInfo.InvariantCulture));
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
