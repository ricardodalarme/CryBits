namespace CryBits.Content.Format.Bundles;

/// <summary>
/// The stable failure codes a bundle read can report.
/// </summary>
/// <remarks>
/// The values are part of the bundle API: telemetry, tests, and the content service switch on them.
/// They must never be renumbered. New codes are appended.
/// </remarks>
public enum ContentBundleErrorCode
{
    /// <summary>The header or footer does not start with the <c>CBND</c> magic.</summary>
    BadMagic = 0,

    /// <summary>The header declares a format version this implementation does not read.</summary>
    UnsupportedVersion = 1,

    /// <summary>The bundle schema identity does not match the schema the caller expects.</summary>
    SchemaMismatch = 2,

    /// <summary>The input ends before a header, section table, payload, or footer is complete.</summary>
    Truncated = 3,

    /// <summary>The section table flags, ordering, offsets, or contiguity are invalid.</summary>
    InvalidSectionTable = 4,

    /// <summary>The section table repeats a section id.</summary>
    DuplicateSection = 5,

    /// <summary>A section payload does not hash to the value recorded in the section table.</summary>
    HashMismatch = 6,

    /// <summary>A section length is inconsistent with its flags, the input bounds, or its payload.</summary>
    LengthMismatch = 7,

    /// <summary>The footer Merkle root does not seal the section table.</summary>
    MerkleMismatch = 8,

    /// <summary>A section marked compressed is not a valid Zstd frame.</summary>
    DecompressionFailed = 9,

    /// <summary>The input continues past the footer.</summary>
    TrailingData = 10,

    /// <summary>
    /// The fixed header is structurally invalid: a reserved or flag bit is set, or it declares a
    /// state the writer cannot produce, such as a non-empty bundle with an empty revision.
    /// </summary>
    InvalidHeader = 11,
}
