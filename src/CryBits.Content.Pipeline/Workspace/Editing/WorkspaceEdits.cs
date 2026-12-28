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

/// <summary>
/// Adds or replaces one UI document.
/// </summary>
/// <remarks>
/// The identity must be non-empty and the document must carry the same identity. The workspace stores
/// the document and its canonical payload without interpreting it.
/// </remarks>
/// <param name="Id">The UI document identity to write.</param>
/// <param name="Document">The document to store. Its identity must equal <paramref name="Id"/>.</param>
public sealed record SetUiDocumentEdit(UiDocumentId Id, UiDocument Document) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.UiDocument(Id);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        ArgumentNullException.ThrowIfNull(Document);

        if (Id.IsEmpty)
        {
            throw EditValidation.Reject("A UI document edit requires a non-empty identity.");
        }

        if (Document.Id != Id)
        {
            throw EditValidation.Reject(
                FormattableString.Invariant(
                    $"The UI document identity '{Document.Id.Value:D}' does not match the edited identity '{Id.Value:D}'."
                )
            );
        }

        return Document;
    }
}
