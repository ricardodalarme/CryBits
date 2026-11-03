using CryBits.Core.Ids;

namespace CryBits.Client.Composition.Content;

/// <summary>
/// Stable identities the offline client and its embedded server share.
/// </summary>
/// <remarks>
/// A single-player session runs both halves in one process, but they still exchange a content revision and
/// a zone identity. They are constants rather than random values so a restart loads the same character row
/// and the same world instead of failing a revision check.
/// </remarks>
public static class OfflineDefaults
{
    /// <summary>The placeholder content revision published before a local bundle is authored.</summary>
    public static ContentRevision ContentRevision { get; } =
        new(Guid.Parse("0c0c0c0c-0c0c-0c0c-0c0c-0c0c0c0c0c0c"));

    /// <summary>The default offline zone identity.</summary>
    public static ZoneId Zone { get; } = new(Guid.Parse("0f0f0f0f-0f0f-0f0f-0f0f-0f0f0f0f0f0f"));

    /// <summary>The default offline map identity.</summary>
    public static MapId Map { get; } = new(Guid.Parse("0d0d0d0d-0d0d-0d0d-0d0d-0d0d0d0d0d0d"));

    /// <summary>The placeholder class identity used before a class catalog is authored.</summary>
    public static ContentId<CryBits.Content.Definitions.ClassDefinition> Class { get; } =
        new(Guid.Parse("0a0a0a0a-0a0a-0a0a-0a0a-0a0a0a0a0a0a"));
}
