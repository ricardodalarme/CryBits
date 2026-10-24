namespace CryBits.Simulation.Harness.Replay;

/// <summary>
/// The structured error of a canonical replay text that cannot be read as a record.
/// </summary>
/// <remarks>
/// A corpus file is a checked-in artifact, so a malformed one is a data error with a location rather than an
/// unhandled exception. <see cref="LineNumber"/> and <see cref="Field"/> identify the exact line and key that
/// failed, <see cref="Reason"/> carries the human-readable cause, and the exception message combines both.
/// </remarks>
public sealed class HarnessReplayParseException : FormatException
{
    /// <summary>Initializes a structured replay parse error.</summary>
    /// <param name="lineNumber">The one-based line number the error was found on.</param>
    /// <param name="field">The canonical field key, or <see langword="null"/> for a document-level error.</param>
    /// <param name="reason">The human-readable reason.</param>
    /// <param name="line">The offending line, or <see langword="null"/> when the line is not available.</param>
    public HarnessReplayParseException(int lineNumber, string? field, string reason, string? line = null)
        : base(BuildMessage(lineNumber, field, reason, line))
    {
        LineNumber = lineNumber;
        Field = field;
        Reason = reason;
        LineContent = line;
    }

    /// <summary>Gets the one-based line number the error was found on.</summary>
    public int LineNumber { get; }

    /// <summary>Gets the canonical field key that failed, or <see langword="null"/> for a document-level error.</summary>
    public string? Field { get; }

    /// <summary>Gets the human-readable reason without the location prefix.</summary>
    public string Reason { get; }

    /// <summary>Gets the offending line, or <see langword="null"/> when it is not available.</summary>
    public string? LineContent { get; }

    /// <summary>Builds the message of one parse error.</summary>
    private static string BuildMessage(int lineNumber, string? field, string reason, string? line)
    {
        var location = field is null
            ? $"line {lineNumber}"
            : $"line {lineNumber} ('{field}')";

        return line is null
            ? $"Invalid replay record at {location}: {reason}"
            : $"Invalid replay record at {location}: {reason} Offending line: '{line}'.";
    }
}
