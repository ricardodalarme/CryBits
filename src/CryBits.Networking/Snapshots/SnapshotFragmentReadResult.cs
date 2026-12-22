namespace CryBits.Networking.Snapshots;

/// <summary>Outcome of decoding one snapshot fragment.</summary>
/// <param name="Success"><see langword="true"/> when a complete, valid fragment was decoded.</param>
/// <param name="Fragment">Decoded fragment; the default value on failure.</param>
/// <param name="Error">Structured failure, or <see langword="null"/> on success.</param>
public readonly record struct SnapshotFragmentReadResult(
    bool Success,
    SnapshotFragment Fragment,
    SnapshotError? Error);
