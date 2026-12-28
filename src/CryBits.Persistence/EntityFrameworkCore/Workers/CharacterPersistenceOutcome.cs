using CryBits.Core.Results;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>How a character snapshot ended up.</summary>
public enum CharacterPersistenceDisposition
{
    /// <summary>The snapshot was written at the next version.</summary>
    Saved = 0,

    /// <summary>The snapshot lost an optimistic race and only safe fields were merged into the newer row.</summary>
    MergedAfterConflict = 1,

    /// <summary>The snapshot could not be written; the stored record is unchanged.</summary>
    Failed = 2,
}

/// <summary>
/// The result of writing one character snapshot.
/// </summary>
/// <param name="CharacterId">The character the snapshot belonged to.</param>
/// <param name="Disposition">What happened to the snapshot.</param>
/// <param name="Error">The failure reason, or <see langword="null"/> on success.</param>
public sealed record CharacterPersistenceOutcome(
    Guid CharacterId,
    CharacterPersistenceDisposition Disposition,
    Error? Error
)
{
    /// <summary>Returns <see langword="true"/> when the snapshot reached durable storage.</summary>
    public bool IsDurable => Disposition is not CharacterPersistenceDisposition.Failed;
}
