using CryBits.Client.Input;
using CryBits.Client.Session;
using CryBits.Client.Settings;

namespace CryBits.Client.Screens;

/// <summary>The player's options, their file, and remembered window positions.</summary>
public sealed class ClientPreferences
{
    private readonly ClientOptionsStore? _store;
    private readonly ScreenTexts _texts;
    private readonly ClientUiLocalPlayer _player;

    internal ClientPreferences(
        ClientOptionsStore? store,
        ScreenTexts texts,
        ClientUiLocalPlayer player,
        InputActionMap defaults
    )
    {
        _store = store;
        _texts = texts;
        _player = player;
        Current = store?.Load(defaults) ?? ClientOptions.Default with { Bindings = defaults };
    }

    /// <summary>The options in effect.</summary>
    public ClientOptions Current { get; private set; }

    /// <summary>What happened to the last change, for the settings window; empty before any.</summary>
    public string Message { get; private set; } = string.Empty;

    /// <summary>Raised after options that affect audio, scale or input bindings change.</summary>
    public event Action<ClientOptions>? Changed;

    /// <summary>Applies options and saves them.</summary>
    /// <param name="options">The new options.</param>
    /// <param name="messageKey">The text that says what happened, or <see langword="null"/> to say nothing.</param>
    public void Apply(ClientOptions options, string? messageKey = "ui.settings.saved")
    {
        ArgumentNullException.ThrowIfNull(options);
        Save(options);
        Changed?.Invoke(Current);
        if (messageKey is not null)
        {
            Message = _texts.Local(messageKey, string.Empty);
        }
    }

    /// <summary>The remembered position of one window for the current player and size.</summary>
    /// <param name="window">The window element name.</param>
    /// <param name="width">The window width in pixels.</param>
    /// <param name="height">The window height in pixels.</param>
    /// <returns>The saved position, or <see langword="null"/> when none was remembered.</returns>
    public WindowPosition? WindowPositionFor(string window, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(window) || width <= 0 || height <= 0)
        {
            return null;
        }

        return Current.Windows.TryGet(window, PlayerKeyText(), width, height, out var position) ? position : null;
    }

    /// <summary>Remembers one window position for the current player and size and saves the options.</summary>
    /// <param name="window">The window element name.</param>
    /// <param name="width">The window width in pixels.</param>
    /// <param name="height">The window height in pixels.</param>
    /// <param name="x">The new horizontal position.</param>
    /// <param name="y">The new vertical position.</param>
    public void RememberWindowPosition(string window, int width, int height, float x, float y)
    {
        if (string.IsNullOrWhiteSpace(window) || width <= 0 || height <= 0 || !float.IsFinite(x) || !float.IsFinite(y))
        {
            return;
        }

        Save(
            Current with
            {
                Windows = Current.Windows.With(window, PlayerKeyText(), width, height, new WindowPosition(x, y)),
            }
        );
    }

    private string PlayerKeyText() => _player.Key.IsEmpty ? string.Empty : _player.Key.Value.ToString("D");

    private void Save(ClientOptions options)
    {
        Current = options.Normalized();
        try
        {
            _store?.Save(Current);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Message = _texts.Local("ui.settings.save_failed", "Could not save the options file.");
        }
    }
}
