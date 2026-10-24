namespace CryBits.Content.Service.Persistence;

/// <summary>
/// Metadata for one uploaded source asset.
/// </summary>
/// <remarks>
/// The bytes live in the content-addressed asset store; the row makes existence checks and retention
/// queries cheap. The hash is the primary key, so an asset is stored at most once.
/// </remarks>
public sealed class AssetEntity
{
    /// <summary>The SHA-256 identity as lowercase hexadecimal.</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>The payload length in bytes.</summary>
    public long Length { get; set; }

    /// <summary>When the asset was first uploaded.</summary>
    public DateTimeOffset UploadedAt { get; set; }
}

/// <summary>
/// The asset references of one revision, used by retention.
/// </summary>
/// <remarks>
/// A reference row is never deleted while its revision exists, so garbage collection can compute the
/// retained asset set without decoding bundles.
/// </remarks>
public sealed class RevisionAssetEntity
{
    /// <summary>The owning revision.</summary>
    public Guid Revision { get; set; }

    /// <summary>The referenced asset hash.</summary>
    public string AssetHash { get; set; } = string.Empty;
}
