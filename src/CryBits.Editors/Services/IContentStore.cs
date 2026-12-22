using CryBits.Content.Catalogs;

namespace CryBits.Editors.Services;

/// <summary>Where an editing session keeps the game it edits.</summary>
public interface IContentStore
{
    /// <summary>Writes the draft.</summary>
    /// <exception cref="ContentConflictException">The stored content changed since it was opened.</exception>
    /// <exception cref="ContentStoreException">The draft cannot be written.</exception>
    Task SaveAsync(ContentSnapshot draft, CancellationToken ct = default);
}

/// <summary>The store cannot write the draft.</summary>
public sealed class ContentStoreException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>The stored content changed outside the editor.</summary>
public sealed class ContentConflictException(string message, Exception? innerException = null)
    : Exception(message, innerException);
