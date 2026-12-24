using System.Globalization;
using CryBits.Client.Input;
using CryBits.Client.Interface;

namespace CryBits.Client;

/// <summary>The key-binding window: rebind keyboard and gamepad controls and save them.</summary>
public sealed partial class ClientScreens
{
    private bool _keyBindingsOpen;
    /// <summary>The list name of the key-binding rows in the default interface.</summary>
    public const string KeyBindingsList = "keybindings.actions";

    /// <summary>The number of binding rows shown on one page of the key-binding window.</summary>
    public const int KeyBindingsPageSize = 10;

    private InputAction? _bindingCaptureAction;
    private string _bindingsMessage = string.Empty;
    private int _bindingPage;

    /// <summary>Whether the key-binding window is open.</summary>
    public bool KeyBindingsOpen
    {
        get => _keyBindingsOpen;
        set
        {
            if (_keyBindingsOpen != value)
            {
                _keyBindingsOpen = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>The action waiting for a key or gamepad button, or <see langword="null"/> when not capturing.</summary>
    public InputAction? BindingCaptureAction => _bindingCaptureAction;

    /// <summary>Whether the window is waiting for the player to press a new control.</summary>
    public bool BindingWaiting => _bindingCaptureAction is not null;

    /// <summary>The zero-based page of binding rows on display.</summary>
    public int BindingPage => _bindingPage;

    /// <summary>The number of pages of binding rows.</summary>
    public int BindingPageCount =>
        Math.Max(1, (InputActions.All.Length + KeyBindingsPageSize - 1) / KeyBindingsPageSize);

    /// <summary>Starts capturing a new control for one action.</summary>
    /// <param name="action">The action to rebind; must not be <see cref="InputAction.None"/>.</param>
    /// <returns><see langword="true"/> when capture started.</returns>
    public bool BeginBinding(InputAction action)
    {
        if (action == InputAction.None)
        {
            return false;
        }

        _bindingCaptureAction = action;
        _bindingsMessage = Format(
            "ui.keys.press",
            "Press a key or gamepad button for {0}, or Escape to cancel.",
            ActionDisplayName(action));
        return true;
    }

    /// <summary>Cancels a pending capture.</summary>
    /// <returns><see langword="true"/> when a capture was active.</returns>
    public bool CancelBindingsCapture()
    {
        if (_bindingCaptureAction is null)
        {
            return false;
        }

        _bindingCaptureAction = null;
        _bindingsMessage = Local("ui.keys.cancelled", "Rebinding cancelled.");
        return true;
    }

    /// <summary>Captures one control for the action waiting for input.</summary>
    /// <param name="control">The pressed keyboard or gamepad control.</param>
    /// <returns><see langword="true"/> when the action was rebound.</returns>
    public bool CaptureBinding(InputControl control)
    {
        if (_bindingCaptureAction is not { } action || control == InputControl.None)
        {
            return false;
        }

        return Rebind(action, control);
    }

    /// <summary>Moves to the next page of binding rows, wrapping at the end.</summary>
    public void NextBindingsPage() => _bindingPage = (_bindingPage + 1) % BindingPageCount;

    /// <summary>Moves to the previous page of binding rows, wrapping at the start.</summary>
    public void PreviousBindingsPage() =>
        _bindingPage = (_bindingPage + BindingPageCount - 1) % BindingPageCount;

    /// <summary>Rebinds one action to one control and saves the options.</summary>
    /// <param name="action">The action to rebind; must not be <see cref="InputAction.None"/>.</param>
    /// <param name="control">The new control; must not be <see cref="InputControl.None"/>.</param>
    /// <returns><see langword="true"/> when the action was rebound.</returns>
    public bool Rebind(InputAction action, InputControl control)
    {
        if (action == InputAction.None || control == InputControl.None)
        {
            return false;
        }

        InputActionMap map = _options.Bindings.ReplaceBinding(action, control);
        _bindingCaptureAction = null;
        _context.Options.Apply(_options with { Bindings = map }, messageKey: null);
        _bindingsMessage = Format(
            "ui.keys.bound",
            "{0} is now {1}.",
            ActionDisplayName(action),
            control.ToBindingName());
        return true;
    }

    /// <summary>Restores the default keyboard and gamepad bindings and saves them.</summary>
    public void ResetBindings()
    {
        _bindingCaptureAction = null;
        _context.Options.Apply(_options with { Bindings = InputActionMap.Default }, messageKey: null);
        _bindingsMessage = Local("ui.keys.reset", "Bindings reset to defaults.");
    }

    /// <summary>The current bindings of one action as a comma-separated list.</summary>
    /// <param name="action">The action to describe.</param>
    /// <returns>The control names, or an empty text when the action is unbound.</returns>
    public string BindingText(InputAction action)
    {
        ReadOnlySpan<InputBinding> bindings = _options.Bindings[action];
        if (bindings.IsEmpty)
        {
            return Local("ui.keys.unbound", "(unbound)");
        }

        var parts = new string[bindings.Length];
        for (var index = 0; index < bindings.Length; index++)
        {
            parts[index] = bindings[index].Control.ToBindingName();
        }

        return string.Join(", ", parts);
    }

    private string KeyBindingsStatus()
    {
        if (_bindingsMessage.Length > 0)
        {
            return _bindingsMessage;
        }

        return Local("ui.keys.hint", "Click an action, then press a key or gamepad button.");
    }

    private IReadOnlyList<ListEntry> KeyBindingRows()
    {
        int page = Math.Clamp(_bindingPage, 0, BindingPageCount - 1);
        int start = page * KeyBindingsPageSize;
        int count = Math.Min(KeyBindingsPageSize, InputActions.All.Length - start);
        var rows = new List<ListEntry>(count);
        for (var index = 0; index < count; index++)
        {
            InputAction action = InputActions.All[start + index];
            InputAction at = action;
            string marker = _bindingCaptureAction == action ? "> " : "  ";
            rows.Add(new ListEntry(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{marker}{ActionDisplayName(action)}: {BindingText(action)}"),
                () => BeginBinding(at)));
        }

        return rows;
    }

    private string ActionDisplayName(InputAction action)
    {
        string fallback = Humanize(action.ToString());
        return Local("ui.input." + action, fallback);
    }

    private static string Humanize(string name)
    {
        var text = new System.Text.StringBuilder(name.Length + 4);
        for (var index = 0; index < name.Length; index++)
        {
            char c = name[index];
            if (index > 0 && char.IsUpper(c) && !char.IsDigit(name[index - 1]))
            {
                text.Append(' ');
            }

            text.Append(c);
        }

        return text.ToString();
    }

    private void BindKeyBindings(InterfaceBindings b)
    {
        b.Flags["window.key_bindings"] = () => KeyBindingsOpen;
        b.Flags["keybindings.waiting"] = () => BindingWaiting;
        b.Values["keybindings.title"] = () => Local("ui.keys.title", "Key bindings");
        b.Values["keybindings.status"] = KeyBindingsStatus;
        b.Values["keybindings.page"] = () => string.Create(
            CultureInfo.InvariantCulture,
            $"{Math.Clamp(_bindingPage, 0, BindingPageCount - 1) + 1}/{BindingPageCount}");
        b.Lists[KeyBindingsList] = KeyBindingRows;
        b.Actions["rpg.open_key_bindings"] = () => KeyBindingsOpen = true;
        b.Actions["rpg.toggle_key_bindings"] = () => KeyBindingsOpen = !KeyBindingsOpen;
        b.Actions["rpg.close_key_bindings"] = () => KeyBindingsOpen = false;
        b.Actions["rpg.key_bindings_reset"] = ResetBindings;
        b.Actions["rpg.key_bindings_next"] = NextBindingsPage;
        b.Actions["rpg.key_bindings_prev"] = PreviousBindingsPage;
        b.Actions["rpg.key_bindings_cancel"] = () =>
        {
            _ = CancelBindingsCapture();
        };
    }
}
