namespace CryBits.Content.Service.Persistence;

/// <summary>
/// The single-row pointer to the live revision.
/// </summary>
/// <remarks>
/// The row makes promotion a one-row read for the server content agent. The invariant that the pointer
/// and the only <see cref="RevisionStatus.Live"/> row agree is enforced by the promotion transaction,
/// which also archives the previous live revision.
/// </remarks>
public sealed class LivePointerEntity
{
    /// <summary>The fixed singleton identity.</summary>
    public const int SingletonId = 1;

    /// <summary>The singleton identity; always <see cref="SingletonId"/>.</summary>
    public int Id { get; set; } = SingletonId;

    /// <summary>The live revision, or <see langword="null"/> before the first promotion.</summary>
    public Guid? Revision { get; set; }

    /// <summary>When the pointer last moved.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The actor that moved the pointer.</summary>
    public string UpdatedBy { get; set; } = string.Empty;

    /// <summary>The optimistic-concurrency version of the pointer row.</summary>
    public int Version { get; set; }
}
