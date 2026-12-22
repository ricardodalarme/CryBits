namespace CryBits.Networking.Errors;

/// <summary>A value cannot be represented on the wire.</summary>
public sealed class ProtocolEncodeException : InvalidOperationException
{
    public ProtocolEncodeException(string message)
        : base(message)
    {
    }

    public ProtocolEncodeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Why a payload could not be read.</summary>
public enum ProtocolDecodeErrorCode : byte
{
    None = 0,
    UnknownMessageId = 1,
    MalformedPayload = 2,
}

/// <summary>Why a payload could not be read.</summary>
public readonly record struct ProtocolDecodeError(ProtocolDecodeErrorCode Code, string? Detail)
{
    public bool IsError => Code != ProtocolDecodeErrorCode.None;

    public override string ToString() => $"{Code}: {Detail}";
}
