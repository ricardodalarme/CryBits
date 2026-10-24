using CryBits.Content.Localization;

namespace CryBits.Client.UI.Composition;

/// <summary>
/// The bootstrap text for the built-in HUD's localization keys.
/// </summary>
/// <remarks>
/// <para>
/// The HUD document stores keys, never translated text. The client host replaces this resolver with the
/// active content localization set, so a published revision controls every label. Before a revision is
/// loaded, the built-in shell still needs readable buttons instead of raw dotted keys, and this table is that
/// graceful default.
/// </para>
/// <para>
/// A key outside the table renders as its own text. That is deliberate: an untranslated label is visible in
/// QA rather than silently blank.
/// </para>
/// </remarks>
public static class HudTextFallback
{
    /// <summary>Resolves one HUD key to its bootstrap text.</summary>
    /// <param name="key">The localization key.</param>
    /// <returns>The bootstrap text, or the key text when no default exists.</returns>
    public static string Resolve(LocalizationKey key) => key.Value switch
    {
        "hud.level" => "Level",
        "hud.button.inventory" => "Inventory",
        "hud.button.settings" => "Settings",
        "hud.death" => "You died.",
        _ => key.Value,
    };
}
