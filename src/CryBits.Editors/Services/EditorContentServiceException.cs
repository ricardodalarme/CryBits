using CryBits.Core.Diagnostics;
using System.Collections.Immutable;

namespace CryBits.Editors.Services;

/// <summary>
/// A content-service operation failed for a reason other than a stale draft base.
/// </summary>
/// <remarks>
/// The exception carries the stable content error code so the shell can present a precise message
/// without parsing a gRPC status or a server sentence.
/// </remarks>
public sealed class EditorContentServiceException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The stable content error code.</param>
    /// <param name="message">The human-readable detail.</param>
    /// <param name="innerException">The underlying failure, or <see langword="null"/>.</param>
    public EditorContentServiceException(
        string errorCode,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }

    /// <summary>The stable content error code, such as <c>unavailable</c> or <c>validation_failed</c>.</summary>
    public string ErrorCode { get; }
}

/// <summary>
/// The content service reported validation errors for the published draft.
/// </summary>
/// <remarks>
/// The service is authoritative at publish time. The editor never replaces this report with a stale
/// local summary; the diagnostics are surfaced in the panel and block the revision.
/// </remarks>
public sealed class EditorContentValidationException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <param name="diagnostics">The service-reported diagnostics.</param>
    public EditorContentValidationException(string message, ImmutableArray<Diagnostic> diagnostics)
        : base(message)
    {
        Diagnostics = diagnostics.IsDefault ? [] : diagnostics;
    }

    /// <summary>The service validation diagnostics.</summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; }
}

/// <summary>
/// The draft was edited against a base revision the service no longer considers current.
/// </summary>
/// <remarks>
/// A stale base is surfaced as a blocking conflict. The editor never retries, merges, or overwrites
/// the newer live revision automatically; the author reopens the workspace at the new base.
/// </remarks>
public sealed class EditorContentConflictException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The human-readable detail.</param>
    /// <param name="innerException">The underlying failure, or <see langword="null"/>.</param>
    public EditorContentConflictException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
