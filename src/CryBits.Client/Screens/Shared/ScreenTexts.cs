using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;

namespace CryBits.Client.Screens.Shared;

/// <summary>The game's texts in the player's language.</summary>
public sealed class ScreenTexts(Func<ContentSnapshot> content)
{
    /// <summary>The localized text of a key, or the key itself.</summary>
    /// <param name="key">The localization key.</param>
    public string Text(LocalizationKey key) =>
        content().Localization.TryGet(key, out string? value) ? value : key.Value;

    /// <summary>The localized text of a key, or a fallback when the game has none.</summary>
    /// <param name="key">The localization key.</param>
    /// <param name="fallback">What to show without one.</param>
    public string Local(string key, string fallback) =>
        content().Localization.TryGet(new LocalizationKey(key), out string? text) ? text : fallback;

    /// <summary><see cref="Local"/> with arguments.</summary>
    /// <param name="key">The localization key.</param>
    /// <param name="fallback">The format to use without one.</param>
    /// <param name="arguments">What fills the format.</param>
    public string Format(string key, string fallback, params object[] arguments) =>
        string.Format(CultureInfo.InvariantCulture, Local(key, fallback), arguments);

    /// <summary>Turns a transport or handshake failure, which reads like a log, into what a player can act on.</summary>
    /// <param name="error">The failure.</param>
    public string Friendly(string error) =>
        error.Contains("unreachable", StringComparison.OrdinalIgnoreCase)
            ? Local(
                "ui.connection.unreachable",
                "The server is not answering. Check that it is running, then try again.")
            : error.Contains("credential", StringComparison.OrdinalIgnoreCase)
                || error.Contains("protocol error", StringComparison.OrdinalIgnoreCase)
                ? Local("ui.connection.bad_credentials", "Wrong user name or password.")
                : error;
}
