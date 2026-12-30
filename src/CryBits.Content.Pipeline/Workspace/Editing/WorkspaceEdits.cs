using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Rules;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// Replaces the game rule tunables.
/// </summary>
/// <remarks>
/// The edit rejects a rule set that was never constructed rather than accepting
/// <c>default(GameRules)</c>, whose zero movement and progression values cannot describe a game.
/// Field-level ranges remain a <c>ContentValidator</c> concern, so an editor can stage a rule set that
/// validation will report instead of having to guess the limits here.
/// </remarks>
/// <param name="Rules">The new rule tunables.</param>
public sealed record SetRuleEdit(GameRules Rules) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Rules();

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        if (!Rules.IsInitialized)
        {
            throw EditValidation.Reject("The rule tunables are not initialized.");
        }

        return Rules;
    }
}

/// <summary>
/// Assigns or removes one localization entry.
/// </summary>
/// <remarks>
/// The locale and key must be non-empty. A <see langword="null"/> value removes the entry; the empty
/// string is stored because an empty translation is a validation warning, not an edit error.
/// </remarks>
/// <param name="Locale">The locale code, such as <c>en</c> or <c>pt-BR</c>.</param>
/// <param name="Key">The localization key.</param>
/// <param name="Value">The localized text, or <see langword="null"/> to remove the entry.</param>
public sealed record SetLocalizationEdit(string Locale, LocalizationKey Key, string? Value) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Localization(Locale, Key);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Locale);

        if (Key.IsEmpty)
        {
            throw EditValidation.Reject("A localization edit requires a non-empty key.");
        }

        return Value;
    }
}

/// <summary>Adds a language. It is kept and saved before it has any translation.</summary>
/// <param name="Locale">The locale code.</param>
public sealed record AddLocaleEdit(string Locale) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Language(Locale);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Locale);
        return string.Empty;
    }
}

/// <summary>
/// Removes a language with all its translations. The fallback language cannot be removed. Stage the
/// removal of its entries with it, so that adding the language again starts empty.
/// </summary>
/// <param name="Locale">The locale code.</param>
public sealed record RemoveLocaleEdit(string Locale) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Language(Locale);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Locale);
        context.TryGetDocument(DocumentPath.FallbackLocale(), out var fallback);
        if (string.Equals(fallback as string, Locale, StringComparison.Ordinal))
        {
            throw EditValidation.Reject("The fallback language cannot be removed. Choose another one first.");
        }

        return null;
    }
}

/// <summary>Chooses the language that answers for a text another language lacks.</summary>
/// <param name="Locale">The locale code of a language of the game.</param>
public sealed record SetFallbackLocaleEdit(string Locale) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.FallbackLocale();

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Locale);
        return Locale;
    }
}
