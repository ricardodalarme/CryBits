namespace CryBits.Content.Pipeline.Diagnostics;

/// <summary>
/// The stable diagnostic codes reported by the content compiler.
/// </summary>
/// <remarks>
/// <para>
/// Every code has the <c>content.compile.&lt;area&gt;.&lt;rule&gt;</c> shape except a handful of
/// single-area codes. The text is part of the tooling contract and must not change once published;
/// only the human-readable message may be reworded.
/// </para>
/// <para>
/// Validation diagnostics reuse the <see cref="CryBits.Content.Validation.ValidationCodes"/> values;
/// the compiler only adds codes for the work that happens outside the immutable snapshot, such as
/// reading files, decoding assets, packing atlases, and writing the bundle.
/// </para>
/// </remarks>
public static class CompileDiagnosticCodes
{
    /// <summary>The request is unusable: a root is missing, or the revision or schema is invalid.</summary>
    public const string InvalidRequest = "content.compile.invalid-request";

    /// <summary>The authoring or asset root does not exist.</summary>
    public const string MissingRoot = "content.compile.missing-root";

    /// <summary>A file the authoring layout requires is missing.</summary>
    public const string MissingFile = "content.compile.missing-file";

    /// <summary>A file exists but cannot be read.</summary>
    public const string ReadFailed = "content.compile.read-failed";

    /// <summary>A document is not valid JSON.</summary>
    public const string MalformedJson = "content.compile.malformed-json";

    /// <summary>A document is valid JSON but does not match the authoring schema.</summary>
    public const string InvalidDocument = "content.compile.invalid-document";

    /// <summary>An identity is missing or is not a canonical UUID.</summary>
    public const string InvalidId = "content.compile.invalid-id";

    /// <summary>Two authoring documents declare the same identity inside one typed catalog.</summary>
    public const string DuplicateId = "content.compile.duplicate-id";

    /// <summary>A field carries a value the compiler cannot map.</summary>
    public const string InvalidValue = "content.compile.invalid-value";

    /// <summary>A named enum value is not defined by the content model.</summary>
    public const string UnknownEnum = "content.compile.unknown-enum";

    /// <summary>An effect names a JSON <c>type</c> the content model has not registered.</summary>
    public const string UnknownEffectType = "content.compile.unknown-effect-type";

    /// <summary>An item uses the removed <c>potionEffects</c> field instead of the shared <c>effects</c> list.</summary>
    public const string LegacyPotionEffects = "content.compile.legacy-potion-effects";

    /// <summary>A referenced asset has no entry in the asset manifest.</summary>
    public const string MissingAsset = "content.compile.missing-asset";

    /// <summary>An asset manifest entry names a file that does not exist.</summary>
    public const string MissingAssetFile = "content.compile.missing-asset-file";

    /// <summary>An asset file extension is not supported by the pipeline.</summary>
    public const string UnsupportedAsset = "content.compile.unsupported-asset";

    /// <summary>A texture or font file cannot be decoded.</summary>
    public const string AssetDecode = "content.compile.asset-decode";

    /// <summary>An image has a zero or negative dimension.</summary>
    public const string EmptyImage = "content.compile.empty-image";

    /// <summary>An image does not fit inside a single atlas page.</summary>
    public const string AtlasOverflow = "content.compile.atlas-overflow";

    /// <summary>Two atlased items would occupy the same page rectangle.</summary>
    public const string AtlasOverlap = "content.compile.atlas-overlap";

    /// <summary>A font atlas requested a size or codepoint the pipeline rejects.</summary>
    public const string FontInvalid = "content.compile.font-invalid";

    /// <summary>A font has no glyph for a codepoint used by authored text.</summary>
    public const string MissingGlyph = "content.compile.font-missing-glyph";

    /// <summary>An audio file is not a supported container or format.</summary>
    public const string AudioInvalid = "content.compile.audio-invalid";

    /// <summary>An OGG asset lacks the manifest metadata needed without decoding it.</summary>
    public const string AudioMetadata = "content.compile.audio-metadata";

    /// <summary>A map chunk carries a palette index outside the map's asset palette.</summary>
    public const string InvalidPalette = "content.compile.map.invalid-palette";

    /// <summary>A map chunk cannot be encoded.</summary>
    public const string InvalidChunk = "content.compile.map.invalid-chunk";

    /// <summary>Two authored chunks share one coordinate.</summary>
    public const string DuplicateChunk = "content.compile.map.duplicate-chunk";

    /// <summary>A UI document has no stable identity.</summary>
    public const string InvalidUiDocument = "content.compile.ui.invalid-document";

    /// <summary>A Gum interface file is not valid JSON or cannot be read as a Gum document.</summary>
    public const string BrokenUiFile = "content.compile.ui.broken-file";

    /// <summary>A Gum interface file names an image, font or other file that is not in the ui folder.</summary>
    public const string MissingUiFile = "content.compile.ui.missing-file";

    /// <summary>The ui folder has Gum files but no Game.gumj interface project.</summary>
    public const string MissingUiProject = "content.compile.ui.missing-project";

    /// <summary>A Gum screen names a binding no built-in value, action, flag or list provides.</summary>
    public const string UnknownUiBinding = "content.compile.ui.unknown-binding";

    /// <summary>A module definition file is wrong.</summary>
    public const string InvalidModuleDefinition = "content.compile.module.invalid-definition";

    /// <summary>A folder under definitions is read by no module of the game.</summary>
    public const string UnknownDefinitionFolder = "content.compile.module.unknown-folder";

    /// <summary>The bundle cannot be assembled or written.</summary>
    public const string BundleFailed = "content.compile.bundle-failed";

    /// <summary>The output path cannot be written.</summary>
    public const string WriteFailed = "content.compile.write-failed";

    /// <summary>Strict mode promoted a warning to a blocking condition.</summary>
    public const string StrictWarning = "content.compile.strict-warning";
}
