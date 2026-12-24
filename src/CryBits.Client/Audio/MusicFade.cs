using CryBits.Core.Ids;

namespace CryBits.Client.Audio;

/// <summary>
/// Decides which music should be heard and how loud: the current track fades out, then the wanted one
/// fades in. <see langword="null"/> is the game's default track. It touches no audio device.
/// </summary>
public sealed class MusicFade
{
    /// <summary>How long one fade takes, in seconds.</summary>
    public const float Seconds = 0.75f;

    private AssetId? _wanted;

    /// <summary>The track that should be playing now.</summary>
    public AssetId? Track { get; private set; }

    /// <summary>The share of the music volume to use, from 0 to 1.</summary>
    public float Level { get; private set; } = 1;

    /// <summary>Asks for a track. It starts once the current one has faded out.</summary>
    public void Want(AssetId? track) => _wanted = track;

    /// <summary>Moves the fade on.</summary>
    /// <param name="elapsed">Seconds since the last call.</param>
    /// <returns>Whether <see cref="Track"/> changed, so the caller has to start it.</returns>
    public bool Advance(float elapsed)
    {
        float step = Math.Max(0, elapsed) / Seconds;
        if (_wanted == Track)
        {
            Level = Math.Min(1, Level + step);
            return false;
        }

        Level = Math.Max(0, Level - step);
        if (Level > 0)
        {
            return false;
        }

        Track = _wanted;
        return true;
    }
}
