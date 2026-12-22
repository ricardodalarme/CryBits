namespace CryBits.Networking.Framing;

/// <summary>Structured reason a frame was rejected.</summary>
/// <param name="Code">Failure classification.</param>
/// <param name="Detail">Deterministic human-readable detail; never <see langword="null"/>.</param>
public readonly record struct FrameError(FrameErrorCode Code, string Detail)
{
    /// <summary>Returns whether this value describes a failure.</summary>
    public bool IsError => Code != FrameErrorCode.None;

    /// <summary>Returns the classification and detail.</summary>
    /// <returns>A deterministic description of the failure.</returns>
    public override string ToString()
    {
        return Code + ": " + Detail;
    }
}
