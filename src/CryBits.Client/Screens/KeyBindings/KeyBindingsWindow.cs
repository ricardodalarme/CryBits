using CryBits.Client.MonoGame;
using System.Globalization;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Screens.KeyBindings;

/// <summary>The key-binding window: rebind keyboard and gamepad controls and save them.</summary>
public sealed class KeyBindingsWindow(ScreenContext context) : ClientWindow(context)
{
    /// <summary>The list name of the key-binding rows in the default interface.</summary>
    public const string KeyBindingsList = "keybindings.actions";

    /// <summary>The number of binding rows shown on one page of the key-binding window.</summary>
    public const int KeyBindingsPageSize = 10;

    private InputAction? _bindingCaptureAction;
    private string _bindingsMessage = string.Empty;
    private int _bindingPage;

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.KeyBindings;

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
        _bindingsMessage = Context.Texts.Format(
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
        _bindingsMessage = Context.Texts.Local("ui.keys.cancelled", "Rebinding cancelled.");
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

        InputActionMap map = Context.Options.Current.Bindings.ReplaceBinding(action, control);
        _bindingCaptureAction = null;
        Context.Options.Apply(Context.Options.Current with { Bindings = map }, messageKey: null);
        _bindingsMessage = Context.Texts.Format(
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
        Context.Options.Apply(Context.Options.Current with { Bindings = InputActionMap.Default }, messageKey: null);
        _bindingsMessage = Context.Texts.Local("ui.keys.reset", "Bindings reset to defaults.");
    }

    /// <summary>The current bindings of one action as a comma-separated list.</summary>
    /// <param name="action">The action to describe.</param>
    /// <returns>The control names, or an empty text when the action is unbound.</returns>
    public string BindingText(InputAction action)
    {
        ReadOnlySpan<InputBinding> bindings = Context.Options.Current.Bindings[action];
        if (bindings.IsEmpty)
        {
            return Context.Texts.Local("ui.keys.unbound", "(unbound)");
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

        return Context.Texts.Local("ui.keys.hint", "Click an action, then press a key or gamepad button.");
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
        return Context.Texts.Local("ui.input." + action, fallback);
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

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        // A focused text box keeps its keys.
        if (BindingCaptureAction is null || GumInterface.HasKeyboardFocus)
        {
            return false;
        }

        ReadCapture(keys);
        return true;
    }

    private void ReadCapture(ScreenKeys keys)
    {
        GamePadState pad = keys.Pad;
        foreach (Keys key in keys.Keyboard.GetPressedKeys())
        {
            if (!keys.Pressed(key))
            {
                continue;
            }

            if (key == Keys.Escape)
            {
                CancelBindingsCapture();
                return;
            }

            InputControl control = MonoGameInput.FromKey(key);
            if (control != InputControl.None)
            {
                CaptureBinding(control);
                return;
            }
        }

        if (pad.IsConnected)
        {
            ReadOnlySpan<Buttons> buttons =
            [
                Buttons.A,
                Buttons.B,
                Buttons.X,
                Buttons.Y,
                Buttons.Back,
                Buttons.Start,
                Buttons.DPadUp,
                Buttons.DPadDown,
                Buttons.DPadLeft,
                Buttons.DPadRight,
                Buttons.LeftShoulder,
                Buttons.RightShoulder,
                Buttons.LeftStick,
                Buttons.RightStick,
                Buttons.BigButton,
            ];
            foreach (Buttons button in buttons)
            {
                if (keys.PadPressed(button))
                {
                    InputControl control = MonoGameInput.FromButton(button);
                    if (control != InputControl.None)
                    {
                        CaptureBinding(control);
                        return;
                    }
                }
            }

            if (keys.PreviousPad.Triggers.Left <= 0.5f && pad.Triggers.Left > 0.5f)
            {
                CaptureBinding(InputControl.GamepadTriggerLeft);
                return;
            }

            if (keys.PreviousPad.Triggers.Right <= 0.5f && pad.Triggers.Right > 0.5f)
            {
                CaptureBinding(InputControl.GamepadTriggerRight);
                return;
            }
        }

    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        b.Values["hud.keys_button"] = () => Context.Texts.Local("ui.hud.keys_button", "Keys (K)");
        b.Values["hud.keybindings_prev"] = () => Context.Texts.Local("ui.hud.keybindings_prev", "Prev");
        b.Values["hud.keybindings_next"] = () => Context.Texts.Local("ui.hud.keybindings_next", "Next");
        b.Values["hud.keybindings_reset"] = () => Context.Texts.Local("ui.hud.keybindings_reset", "Defaults");
        b.Flags["window.key_bindings"] = () => IsOpen;
        b.Flags["keybindings.waiting"] = () => BindingWaiting;
        b.Values["keybindings.title"] = () => Context.Texts.Local("ui.keys.title", "Key bindings");
        b.Values["keybindings.status"] = KeyBindingsStatus;
        b.Values["keybindings.page"] = () => string.Create(
            CultureInfo.InvariantCulture,
            $"{Math.Clamp(_bindingPage, 0, BindingPageCount - 1) + 1}/{BindingPageCount}");
        b.Lists[KeyBindingsList] = KeyBindingRows;
        b.Actions["rpg.open_key_bindings"] = () => IsOpen = true;
        b.Actions["rpg.toggle_key_bindings"] = () => IsOpen = !IsOpen;
        b.Actions["rpg.close_key_bindings"] = () => IsOpen = false;
        b.Actions["rpg.key_bindings_reset"] = ResetBindings;
        b.Actions["rpg.key_bindings_next"] = NextBindingsPage;
        b.Actions["rpg.key_bindings_prev"] = PreviousBindingsPage;
        b.Actions["rpg.key_bindings_cancel"] = () =>
        {
            _ = CancelBindingsCapture();
        };
    }
}
