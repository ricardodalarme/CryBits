using System.Text.Json;
using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Commands;

/// <summary>Helpers connecting <see cref="CommandRejectionReason"/> to <see cref="RefusalRegistry"/>.</summary>
public static class RefusalExtensions
{
    /// <summary>Registers the text of an engine <see cref="CommandRejectionReason"/>.</summary>
    /// <param name="game">The game builder.</param>
    /// <param name="reason">The engine refusal reason.</param>
    /// <param name="fallbackText">The English fallback text when its <c>ui.refusal.*</c> key is missing.</param>
    /// <param name="textKey">Optional localization key override; defaults to <c>ui.refusal.&lt;snake_case&gt;</c>.</param>
    public static GameBuilder AddRefusal(
        this GameBuilder game,
        CommandRejectionReason reason,
        string fallbackText,
        string? textKey = null
    )
    {
        ArgumentNullException.ThrowIfNull(game);
        return game.AddEngineRefusal(NameOf(reason), checked((ushort)reason), textKey ?? KeyOf(reason), fallbackText);
    }

    /// <summary>Finds a refusal by its engine enum value.</summary>
    public static bool TryGet(this RefusalRegistry registry, CommandRejectionReason reason, out RefusalEntry? entry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry.TryGet(checked((ushort)reason), out entry);
    }

    /// <summary>Derives the default <c>ui.refusal.</c> localization key for an engine refusal enum value.</summary>
    /// <param name="reason">The refusal reason.</param>
    public static string KeyOf(CommandRejectionReason reason) =>
        "ui.refusal." + JsonNamingPolicy.SnakeCaseLower.ConvertName(reason.ToString());

    /// <summary>Derives the default <c>rpg.</c> name for an engine refusal enum value.</summary>
    /// <param name="reason">The refusal reason.</param>
    public static string NameOf(CommandRejectionReason reason) =>
        "rpg." + JsonNamingPolicy.SnakeCaseLower.ConvertName(reason.ToString());
}
