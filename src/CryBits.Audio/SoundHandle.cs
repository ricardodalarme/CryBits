namespace CryBits.Audio;

/// <summary>
/// The backend identity of one loaded sound effect.
/// </summary>
/// <remarks>
/// <para>
/// A handle is opaque to the engine: only the backend that produced it can interpret it. Zero is
/// reserved for "no sound", so a default-constructed handle is never played.
/// </para>
/// <para>
/// A handle stays valid until the engine unloads it during content activation or disposal. Handles are
/// never reused by a backend, so a stale handle can only address the asset it was created for.
/// </para>
/// </remarks>
/// <param name="Value">The backend-assigned value; zero means no sound.</param>
public readonly record struct SoundHandle(int Value)
{
    /// <summary>The handle that names no sound.</summary>
    public static readonly SoundHandle None = new(0);

    /// <summary>Returns whether this handle names no sound.</summary>
    public bool IsNone => Value == 0;
}
