namespace CryBits.Editors.Modules.Localization;

/// <summary>
/// The stable diagnostic codes reported by the Localization editor.
/// </summary>
/// <remarks>
/// These codes cover editor-side translation completeness and placeholder consistency. Content validation
/// keeps its own <c>content.localization.*</c> codes for referenced keys and empty text; the editor does not
/// duplicate those rules.
/// </remarks>
public static class LocalizationDiagnosticCodes
{
    /// <summary>A key exists in a locale but not in the fallback locale.</summary>
    public const string MissingFallbackKey = "localization.editor.missing-fallback-key";

    /// <summary>A non-fallback locale does not define a key the fallback locale defines.</summary>
    public const string MissingTranslation = "localization.editor.missing-translation";

    /// <summary>A translation's <c>{0}</c>/<c>{name}</c> placeholders differ from the fallback locale.</summary>
    public const string PlaceholderMismatch = "localization.editor.placeholder-mismatch";
}
