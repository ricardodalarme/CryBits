namespace CryBits.Content.Pipeline.Tools;

/// <summary>
/// An edit or query through the content tools was refused with a stable error code and readable reason.
/// </summary>
/// <remarks>
/// The message is safe to show to an agent or a person. The code is stable text that tool callers and
/// tests can match without parsing the prose.
/// </remarks>
public sealed class ContentToolException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="code">The stable error code, such as <c>content.path.outside-project</c>.</param>
    /// <param name="message">The readable reason.</param>
    /// <param name="innerException">The underlying failure, when any.</param>
    public ContentToolException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
    }

    /// <summary>The stable error code.</summary>
    public string Code { get; }
}
