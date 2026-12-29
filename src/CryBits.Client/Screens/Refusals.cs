using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Client.Screens;

/// <summary>What the player is told when the server refuses a request.</summary>
public static class Refusals
{
    /// <summary>What to tell the player about a refused request, or <see langword="null"/> to stay quiet.</summary>
    /// <param name="reason">Why the server refused.</param>
    /// <param name="refusals">The game's registered refusals, or the built-in ones when omitted.</param>
    public static string? Refusal(CommandRejectionReason reason, RefusalRegistry? refusals = null) =>
        Lookup(reason, refusals)?.FallbackText;

    /// <summary>The localized words for a refused request, or <see langword="null"/> to stay quiet.</summary>
    /// <param name="texts">The localized screen strings.</param>
    /// <param name="reason">Why the server refused.</param>
    /// <param name="refusals">The game's registered refusals, or the built-in ones when omitted.</param>
    public static string? Text(ScreenTexts texts, CommandRejectionReason reason, RefusalRegistry? refusals = null) =>
        Lookup(reason, refusals) is { } entry ? texts.Local(entry.TextKey, entry.FallbackText) : null;

    /// <summary>The localized words for a named refusal (such as a game module's own refusal).</summary>
    /// <param name="texts">The localized screen strings.</param>
    /// <param name="nameOrKey">The refusal name or localization key.</param>
    /// <param name="refusals">The game's registered refusals, or the built-in ones when omitted.</param>
    public static string Text(ScreenTexts texts, string nameOrKey, RefusalRegistry? refusals = null)
    {
        ArgumentNullException.ThrowIfNull(nameOrKey);
        var registry = refusals is { Entries.Length: > 0 } ? refusals : RpgShared.Model.Refusals;
        return registry.TryGet(nameOrKey, out var entry) && entry is not null
            ? texts.Local(entry.TextKey, entry.FallbackText)
            : texts.Local(nameOrKey, nameOrKey);
    }

    /// <summary>The localization key for a refused request, or <see langword="null"/> when it stays quiet.</summary>
    /// <param name="reason">Why the server refused.</param>
    /// <param name="refusals">The game's registered refusals, or the built-in ones when omitted.</param>
    /// <returns>The refusal's localization key, or <see langword="null"/>.</returns>
    public static string? Key(CommandRejectionReason reason, RefusalRegistry? refusals = null) =>
        Lookup(reason, refusals)?.TextKey;

    private static RefusalEntry? Lookup(CommandRejectionReason reason, RefusalRegistry? refusals)
    {
        var registry = refusals is { Entries.Length: > 0 } ? refusals : RpgShared.Model.Refusals;
        return registry.TryGet(reason, out var entry) ? entry
            : RpgShared.Model.Refusals.TryGet(reason, out var builtIn) ? builtIn
            : null;
    }
}
