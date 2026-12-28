namespace CryBits.Networking.Snapshots;

/// <summary>Outcome of decoding a keyframe request.</summary>
/// <param name="Success"><see langword="true"/> when a complete request was decoded.</param>
/// <param name="Request">Decoded request; the default value on failure.</param>
/// <param name="Error">Structured failure, or <see langword="null"/> on success.</param>
public readonly record struct KeyframeRequestReadResult(
    bool Success,
    KeyframeRequestData Request,
    SnapshotError? Error
);

/// <summary>Outcome of decoding a keyframe response.</summary>
/// <param name="Success"><see langword="true"/> when a complete response was decoded.</param>
/// <param name="Response">Decoded response; the default value on failure.</param>
/// <param name="Error">Structured failure, or <see langword="null"/> on success.</param>
public readonly record struct KeyframeResponseReadResult(
    bool Success,
    KeyframeResponseData Response,
    SnapshotError? Error
);
