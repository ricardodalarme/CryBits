namespace CryBits.Content.Format.Bundles;

/// <summary>
/// One structured failure produced while reading a bundle.
/// </summary>
/// <param name="Code">The stable failure code.</param>
/// <param name="Message">A human-readable description of the failed validation.</param>
/// <param name="Offset">
/// The byte offset the failure refers to, or <see langword="null"/> when the failure is not tied to a
/// specific position. The offset is always relative to the start of the bundle.
/// </param>
/// <remarks>
/// The error is data, not an exception: a corrupt bundle is expected input at a trust boundary, so a
/// read failure must be reportable without unwinding.
/// </remarks>
public readonly record struct ContentBundleError(ContentBundleErrorCode Code, string Message, long? Offset);
