namespace CryBits.Audio;

/// <summary>
/// The backend identity of one loaded music track.
/// </summary>
/// <remarks>
/// Music is streamed through a single global player, so at most one music handle is audible at a time.
/// Zero is reserved for "no music", so a default-constructed handle is never played.
/// </remarks>
/// <param name="Value">The backend-assigned value; zero means no music.</param>
public readonly record struct MusicHandle(int Value)
{
    /// <summary>The handle that names no music.</summary>
    public static readonly MusicHandle None = new(0);

    /// <summary>Returns whether this handle names no music.</summary>
    public bool IsNone => Value == 0;
}
