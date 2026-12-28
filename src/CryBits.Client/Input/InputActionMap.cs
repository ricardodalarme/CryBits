using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace CryBits.Client.Input;

/// <summary>
/// An immutable action map: which controls trigger which actions, and the analog deadzone.
/// </summary>
/// <remarks>
/// <para>
/// Bindings are data, not code. A map is built by parsing the text a content or configuration file
/// contains, or by composing it with <see cref="WithBinding"/>; there is no mutable global keyboard
/// table and no rebinding side channel. A reload produces a new map and
/// <see cref="InputState.SetMap"/> swaps it without losing the held state.
/// </para>
/// <para>
/// The text format is line based. Blank lines and lines starting with <c>#</c> are ignored. A line is
/// either <c>action = control, control, ...</c> or the special <c>deadzone = 0..1</c>. Names are
/// case-insensitive; the action is an <see cref="InputAction"/> name, and a control is an
/// <see cref="InputControl"/> name or one of the short aliases <c>Up</c>, <c>Down</c>, <c>Left</c>,
/// <c>Right</c>, <c>Esc</c>, <c>Return</c>, <c>Ctrl</c>, <c>Mouse1</c>, <c>Mouse2</c>,
/// <c>Mouse3</c>. An empty right side unbinds the action. When an action appears twice, the later line
/// replaces the earlier one, so a layer can override a default without restating the whole file.
/// </para>
/// </remarks>
public sealed class InputActionMap
{
    /// <summary>The default analog deadzone, 0.2.</summary>
    public const float DefaultDeadzone = 0.2f;

    private static readonly InputBinding[] NoBindings = [];

    private readonly Dictionary<InputAction, InputBinding[]> _bindings;
    private readonly InputAction[] _boundActions;

    /// <summary>Creates an empty map.</summary>
    /// <param name="deadzone">The analog deadzone in 0..1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="deadzone"/> is outside 0..1.</exception>
    public InputActionMap(float deadzone = DefaultDeadzone)
        : this([], deadzone) { }

    private InputActionMap(Dictionary<InputAction, InputBinding[]> bindings, float deadzone)
    {
        if (!float.IsFinite(deadzone) || deadzone < 0f || deadzone > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(deadzone), deadzone, "The deadzone must be in 0..1.");
        }

        _bindings = bindings;
        Deadzone = deadzone;

        var actions = new List<InputAction>(bindings.Count);
        foreach (var action in bindings.Keys)
        {
            actions.Add(action);
        }

        actions.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));
        _boundActions = [.. actions];
        BoundActions = new ReadOnlyCollection<InputAction>(_boundActions);
    }

    /// <summary>A map with no bindings and the default deadzone.</summary>
    public static InputActionMap Empty { get; } = new();

    /// <summary>The default game bindings: WASD plus arrows and the standard gamepad.</summary>
    public static InputActionMap Default { get; } = Parse(DefaultBindings);

    /// <summary>The analog deadzone applied to stick directions and triggers, in 0..1.</summary>
    public float Deadzone { get; }

    /// <summary>The actions that have at least one binding, in enum order.</summary>
    public IReadOnlyList<InputAction> BoundActions { get; }

    /// <summary>The text of the default game bindings.</summary>
    public static string DefaultBindings => """
        # CryBits default bindings. Edit or replace this file to rebind.
        deadzone = 0.2

        MoveUp = W, Up, GamepadDpadUp, GamepadLeftStickUp
        MoveDown = S, Down, GamepadDpadDown, GamepadLeftStickDown
        MoveLeft = A, Left, GamepadDpadLeft, GamepadLeftStickLeft
        MoveRight = D, Right, GamepadDpadRight, GamepadLeftStickRight
        Run = Shift, GamepadShoulderRight, GamepadTriggerRight
        Attack = Space, MouseLeft, GamepadX
        Interact = E, GamepadA
        TargetNext = Tab, GamepadShoulderLeft
        TargetAlly = R, GamepadB
        TargetClear = X, GamepadStickRight
        Inventory = I, GamepadY
        Chat = Enter
        Menu = Escape, GamepadStart
        ToggleDebug = F3
        Hotbar1 = Digit1, GamepadRightStickUp
        Hotbar2 = Digit2, GamepadRightStickRight
        Hotbar3 = Digit3, GamepadRightStickDown
        Hotbar4 = Digit4, GamepadRightStickLeft
        Hotbar5 = Digit5
        Hotbar6 = Digit6
        Hotbar7 = Digit7
        Hotbar8 = Digit8
        Hotbar9 = Digit9
        Hotbar0 = Digit0
        Party = P
        Trade = T
        Settings = O
        Character = C
        Quests = J
        Mute = M
        Pickup = F
        DropItem = Q
        CombatLog = L
        LinkItem = K
        Crafting = H
        Spells = B
        Map = N
        Emotes = G, GamepadStickLeft
        Profile = V, GamepadBack
        """;

    /// <summary>Gets the controls bound to one action.</summary>
    /// <param name="action">The action to query.</param>
    /// <returns>The bindings in declaration order, or an empty span when the action is unbound.</returns>
    public ReadOnlySpan<InputBinding> this[InputAction action] =>
        _bindings.TryGetValue(action, out var bindings) ? bindings : NoBindings;

    /// <summary>Returns whether an action has at least one binding.</summary>
    /// <param name="action">The action to query.</param>
    public bool IsBound(InputAction action) => _bindings.ContainsKey(action);

    /// <summary>Returns whether an action is active in a sample.</summary>
    /// <param name="action">The action to resolve.</param>
    /// <param name="sample">The sample to resolve it against.</param>
    /// <returns><see langword="true"/> when any bound control is active.</returns>
    public bool IsActive(InputAction action, in InputSample sample)
    {
        foreach (var binding in this[action])
        {
            if (sample.IsActive(binding.Control, Deadzone))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Adds the default bindings newer than a saved map, leaving out any control the map already uses.
    /// </summary>
    /// <returns>A new map, or this one when nothing was missing.</returns>
    public InputActionMap WithNewDefaults() => WithNewDefaults(Default);

    /// <summary>
    /// Adds the default bindings newer than a saved map, including the game's own named actions,
    /// leaving out any control the map already uses.
    /// </summary>
    /// <param name="defaults">The full default map of the game.</param>
    /// <returns>A new map, or this one when nothing was missing.</returns>
    public InputActionMap WithNewDefaults(InputActionMap defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        var map = this;
        foreach (var action in defaults.BoundActions)
        {
            if (InputActions.All.Contains(action) || map.IsBound(action))
            {
                continue;
            }

            foreach (var binding in defaults[action])
            {
                map = map.WithBinding(action, binding.Control);
            }
        }

        foreach (
            var action in (ReadOnlySpan<InputAction>)
                [
                    InputAction.TargetAlly,
                    InputAction.TargetClear,
                    InputAction.Emotes,
                    InputAction.Profile,
                    InputAction.LinkItem,
                    InputAction.Crafting,
                ]
        )
        {
            if (!map.IsBound(action))
            {
                foreach (var binding in defaults[action])
                {
                    map = map.WithUnused(action, binding.Control);
                }
            }
        }

        map = map.WithUnused(InputAction.Hotbar1, InputControl.GamepadRightStickUp);
        map = map.WithUnused(InputAction.Hotbar2, InputControl.GamepadRightStickRight);
        map = map.WithUnused(InputAction.Hotbar3, InputControl.GamepadRightStickDown);
        return map.WithUnused(InputAction.Hotbar4, InputControl.GamepadRightStickLeft);
    }

    private InputActionMap WithUnused(InputAction action, InputControl control)
    {
        var binding = new InputBinding(control);
        return _bindings.Values.Any(bound => Array.IndexOf(bound, binding) >= 0) ? this : WithBinding(action, control);
    }

    /// <summary>Returns a new map with one more binding for an action.</summary>
    /// <param name="action">The action to bind; must not be <see cref="InputAction.None"/>.</param>
    /// <param name="control">The control to add; must not be <see cref="InputControl.None"/>.</param>
    /// <returns>A new map; this instance is unchanged.</returns>
    /// <exception cref="ArgumentException">The action or control is <c>None</c>, or the binding exists.</exception>
    public InputActionMap WithBinding(InputAction action, InputControl control)
    {
        if (action.IsNone)
        {
            throw new ArgumentException("A binding needs a real action.", nameof(action));
        }

        if (control == InputControl.None)
        {
            throw new ArgumentException("A binding needs a real control.", nameof(control));
        }

        var bindings = CopyBindings();
        var existing = bindings.TryGetValue(action, out var list) ? list : NoBindings;

        var binding = new InputBinding(control);
        if (Array.IndexOf(existing, binding) >= 0)
        {
            throw new ArgumentException("The action already binds this control.", nameof(control));
        }

        var next = new InputBinding[existing.Length + 1];
        existing.CopyTo(next, 0);
        next[^1] = binding;
        bindings[action] = next;

        return new InputActionMap(bindings, Deadzone);
    }

    /// <summary>Returns a new map with one action bound to exactly one control.</summary>
    /// <param name="action">The action to rebind; must not be <see cref="InputAction.None"/>.</param>
    /// <param name="control">The control that should trigger it; must not be <see cref="InputControl.None"/>.</param>
    /// <returns>A new map; this instance is unchanged.</returns>
    /// <exception cref="ArgumentException">The action or control is <c>None</c>.</exception>
    public InputActionMap ReplaceBinding(InputAction action, InputControl control)
    {
        if (action.IsNone)
        {
            throw new ArgumentException("A binding needs a real action.", nameof(action));
        }

        if (control == InputControl.None)
        {
            throw new ArgumentException("A binding needs a real control.", nameof(control));
        }

        var bindings = CopyBindings();
        bindings[action] = [new InputBinding(control)];
        return new InputActionMap(bindings, Deadzone);
    }

    /// <summary>Returns a new map without the bindings of one action.</summary>
    /// <param name="action">The action to unbind.</param>
    /// <returns>A new map; this instance is unchanged.</returns>
    public InputActionMap WithoutBindings(InputAction action)
    {
        var bindings = CopyBindings();
        bindings.Remove(action);
        return new InputActionMap(bindings, Deadzone);
    }

    /// <summary>Returns a new map with a different analog deadzone.</summary>
    /// <param name="deadzone">The deadzone in 0..1.</param>
    /// <returns>A new map; this instance is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="deadzone"/> is outside 0..1.</exception>
    public InputActionMap WithDeadzone(float deadzone) => new(CopyBindings(), deadzone);

    /// <summary>Formats the map as binding-file text.</summary>
    /// <returns>Text that <see cref="Parse"/> reads back into an equal map.</returns>
    public string ToText()
    {
        var text = new StringBuilder();
        text.Append("deadzone = ").AppendLine(Deadzone.ToString("R", CultureInfo.InvariantCulture));

        foreach (var action in _boundActions)
        {
            text.Append(action.Name).Append(" = ");

            var bindings = _bindings[action];
            for (var i = 0; i < bindings.Length; i++)
            {
                if (i > 0)
                {
                    text.Append(", ");
                }

                text.Append(bindings[i].Control.ToBindingName());
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    /// <summary>Parses binding-file text.</summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="known">The game's registered actions, or <see langword="null"/>.</param>
    /// <returns>The parsed map.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException">A line is malformed or names an unknown action or control.</exception>
    public static InputActionMap Parse(string text, IEnumerable<InputAction>? known = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!TryParse(text, known, out var map, out var error))
        {
            throw new FormatException(error);
        }

        return map;
    }

    /// <summary>Attempts to parse binding-file text.</summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="map">The parsed map, or <see langword="null"/> on failure.</param>
    /// <param name="error">A line-numbered explanation on failure, otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the text parsed.</returns>
    public static bool TryParse(
        string? text,
        [NotNullWhen(true)] out InputActionMap? map,
        [NotNullWhen(false)] out string? error
    ) => TryParse(text, null, out map, out error);

    /// <summary>Attempts to parse binding-file text, accepting the given game actions too.</summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="known">The game's registered actions, or <see langword="null"/>.</param>
    /// <param name="map">The parsed map, or <see langword="null"/> on failure.</param>
    /// <param name="error">A line-numbered explanation on failure, otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the text parsed.</returns>
    public static bool TryParse(
        string? text,
        IEnumerable<InputAction>? known,
        [NotNullWhen(true)] out InputActionMap? map,
        [NotNullWhen(false)] out string? error
    )
    {
        map = null;
        error = null;

        if (text is null)
        {
            error = "The binding text is null.";
            return false;
        }

        var bindings = new Dictionary<InputAction, InputBinding[]>();
        var deadzone = DefaultDeadzone;
        var lines = text.Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                error = LineError(i, "expected 'action = control, ...'.");
                return false;
            }

            var name = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();

            if (name.Equals("deadzone", StringComparison.OrdinalIgnoreCase))
            {
                if (
                    !float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    || !float.IsFinite(parsed)
                    || parsed < 0f
                    || parsed > 1f
                )
                {
                    error = LineError(i, "the deadzone must be a number in 0..1.");
                    return false;
                }

                deadzone = parsed;
                continue;
            }

            // Saved files from when the key screen and the equipment window had shortcuts still name them.
            if (
                name.Equals("KeyBindings", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Equipment", StringComparison.OrdinalIgnoreCase)
            )
            {
                continue;
            }

            if (
                name.Length == 0
                || char.IsAsciiDigit(name[0])
                || name[0] is '-' or '+'
                || !TryParseAction(name, known, out var action)
            )
            {
                error = LineError(i, $"'{name}' is not a known action.");
                return false;
            }

            var controls = new List<InputBinding>();
            if (value.Length > 0)
            {
                foreach (var part in value.Split(','))
                {
                    var controlText = part.Trim();
                    if (!InputControlExtensions.TryParse(controlText, out var control))
                    {
                        error = LineError(i, $"'{controlText}' is not a known control.");
                        return false;
                    }

                    var binding = new InputBinding(control);
                    if (!controls.Contains(binding))
                    {
                        controls.Add(binding);
                    }
                }
            }

            if (controls.Count == 0)
            {
                bindings.Remove(action);
            }
            else
            {
                bindings[action] = [.. controls];
            }
        }

        map = new InputActionMap(bindings, deadzone);
        return true;
    }

    private static string LineError(int index, string message) =>
        string.Create(CultureInfo.InvariantCulture, $"Line {index + 1}: {message}");

    private static bool TryParseAction(string name, IEnumerable<InputAction>? known, out InputAction action)
    {
        // Exact name matching rejects numeric values and combined comma-separated names.
        foreach (var candidate in InputActions.All)
        {
            if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                action = candidate;
                return true;
            }
        }

        if (known is not null)
        {
            foreach (var candidate in known)
            {
                if (!candidate.IsNone && string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    action = candidate;
                    return true;
                }
            }
        }

        action = InputAction.None;
        return false;
    }

    private Dictionary<InputAction, InputBinding[]> CopyBindings()
    {
        var copy = new Dictionary<InputAction, InputBinding[]>(_bindings.Count);
        foreach (var pair in _bindings)
        {
            copy.Add(pair.Key, [.. pair.Value]);
        }

        return copy;
    }
}
