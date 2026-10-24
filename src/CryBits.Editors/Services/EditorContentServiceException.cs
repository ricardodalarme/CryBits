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
