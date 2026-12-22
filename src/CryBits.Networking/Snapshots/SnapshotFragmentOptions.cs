namespace CryBits.Networking.Snapshots;

/// <summary>
/// Limits applied while splitting and decoding snapshot fragments.
/// </summary>
/// <param name="MaxFragmentPayloadBytes">
/// Largest accepted fragment payload. The default fits a conservative datagram
/// MTU after the frame and fragment headers.
/// </param>
/// <param name="MaxSnapshotBytes">
/// Largest accepted reassembled snapshot. A set that could grow past this bound
/// is rejected before any buffer is allocated.
/// </param>
public readonly record struct SnapshotFragmentOptions(
    int MaxFragmentPayloadBytes,
    int MaxSnapshotBytes)
{
    /// <summary>Default fragment and reassembly limits.</summary>
    public static SnapshotFragmentOptions Default => new(DefaultMaxFragmentPayloadBytes, DefaultMaxSnapshotBytes);

    /// <summary>Default fragment payload limit (1 KiB).</summary>
    public const int DefaultMaxFragmentPayloadBytes = 1024;

    /// <summary>Default reassembled snapshot limit (64 KiB).</summary>
    public const int DefaultMaxSnapshotBytes = 64 * 1024;

    /// <summary>Returns whether both limits are positive and encodable.</summary>
    /// <returns><see langword="true"/> for a usable limit pair.</returns>
    public bool IsValid =>
        MaxFragmentPayloadBytes is > 0 and <= ushort.MaxValue && MaxSnapshotBytes > 0;
}
