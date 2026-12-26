using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;

namespace CryBits.Content.Validation;

/// <summary>
/// Validates a published <see cref="ContentSnapshot"/> before it is published, served, or saved.
/// </summary>
/// <remarks>
/// <para>
/// Validation is a pure read of the snapshot: it never mutates a catalog and never throws for
/// invalid content. Every problem becomes a <see cref="CryBits.Core.Diagnostics.Diagnostic"/> on the
/// returned <see cref="ValidationReport"/>, which is ordered by severity (errors first), then code,
/// then source.
/// </para>
/// <para>
/// The rules are grouped by concern: identity and schema, cross-catalog references, map geometry,
/// gameplay balance, asset metadata, and localization. A single pass collects every violation
/// instead of stopping at the first one.
/// </para>
/// </remarks>
public static class ContentValidator
{
    /// <summary>Validates one content snapshot.</summary>
    /// <param name="snapshot">The snapshot to validate.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effect discriminators, or <see langword="null"/> for
    /// <see cref="ContentVocabulary.BuiltIn"/>.
    /// </param>
    /// <returns>A report holding every diagnostic found, in deterministic order.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="snapshot"/> is <see langword="null"/>. Null is a caller error, not invalid
    /// content.
    /// </exception>
    /// <remarks>
    /// The snapshot is not modified. Validation reads the same catalog instances the caller passed in
    /// and allocates only the report and its working set.
    /// </remarks>
    public static ValidationReport Validate(ContentSnapshot snapshot, ContentVocabulary? effects = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var context = new ValidationContext(snapshot, effects);

        IdentityRules.Validate(context);
        ReferenceRules.Validate(context);
        EffectRules.Validate(context);
        SpatialRules.Validate(context);
        GameplayRules.Validate(context);
        StatRules.Validate(context);
        AssetRules.Validate(context);
        EventRules.Validate(context);
        LocalizationRules.Validate(context);

        return context.ToReport();
    }
}
