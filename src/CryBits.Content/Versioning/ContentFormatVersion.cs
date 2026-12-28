using CryBits.Content.Serialization;

namespace CryBits.Content.Versioning;

/// <summary>
/// The bundle format version as read from or written to a bundle header.
/// </summary>
/// <remarks>
/// Format versions are incremented when the byte layout or the validation rules change in a way an
/// older reader cannot accept. The reader rejects every version it does not implement instead of
/// guessing at the layout.
/// </remarks>
public readonly record struct ContentFormatVersion(ushort Value)
{
    /// <summary>The first published format version.</summary>
    public static readonly ContentFormatVersion V1 = new(ContentBundleFormat.CurrentVersion);

    /// <summary>The version this implementation writes and accepts.</summary>
    public static ContentFormatVersion Current => V1;

    /// <summary>Returns <see langword="true"/> when this implementation can read the version.</summary>
    public bool IsSupported => Value == V1.Value;
}
