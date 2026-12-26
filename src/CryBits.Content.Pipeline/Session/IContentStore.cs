using CryBits.Content.Catalogs;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Session;

/// <summary>Where a <see cref="ProjectSession"/> saves, such as a game folder.</summary>
public interface IContentStore
{
    /// <summary>Writes a draft.</summary>
    /// <param name="draft">The draft.</param>
    /// <exception cref="ContentConflictException">Another program changed what would be overwritten.</exception>
    /// <exception cref="ContentStoreException">The draft cannot be written.</exception>
    void Save(ContentSnapshot draft);

    /// <summary>Problems with what the store holds that the content model does not see.</summary>
    IReadOnlyList<Diagnostic> Check() => [];
}

/// <summary>A draft could not be written.</summary>
public sealed class ContentStoreException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Another program changed what a save would overwrite.</summary>
public sealed class ContentConflictException(string message, Exception? innerException = null)
    : Exception(message, innerException);
