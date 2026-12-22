namespace CryBits.Networking.Abstractions;

/// <summary>
/// Stable identity of one transport session.
/// </summary>
/// <remarks>
/// A session id is minted by the transport when a connection is established and stays constant until
/// the session is closed. It is not an entity key and must never be reused across connections.
/// </remarks>
public readonly record struct SessionId(Guid Value)
{
    /// <summary>The empty session id. Never assign this to a live session.</summary>
    public static readonly SessionId Empty = new(Guid.Empty);

    /// <summary>Returns <see langword="true"/> when this id carries no value.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("N");
}
