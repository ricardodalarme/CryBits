using CryBits.Core.Math;

namespace CryBits.Client.Audio;

/// <summary>
/// Pure audio math for world sounds: distance falloff, left-right pan and small pitch changes.
/// </summary>
public static class SpatialAudio
{
    /// <summary>Distance in tiles within which a world sound plays at full volume.</summary>
    public const int FullVolumeTiles = 1;

    /// <summary>Distance in tiles at or beyond which a world sound is silent.</summary>
    public const int MaxHearingTiles = 14;

    /// <summary>Horizontal distance in tiles that produces full left or right stereo pan.</summary>
    public const int FullPanTiles = 8;

    /// <summary>Computes volume (0..1) and stereo pan (-1..1) from a sound source to the listener.</summary>
    /// <param name="sourceX">Sound source X in world units.</param>
    /// <param name="sourceY">Sound source Y in world units.</param>
    /// <param name="listenerX">Listener X in world units.</param>
    /// <param name="listenerY">Listener Y in world units.</param>
    /// <param name="volume">Resulting volume multiplier in 0..1.</param>
    /// <param name="pan">Resulting stereo pan in -1 (left) to 1 (right).</param>
    public static void Attenuate(
        int sourceX,
        int sourceY,
        int listenerX,
        int listenerY,
        out float volume,
        out float pan)
    {
        float dx = (sourceX - listenerX) / (float)WorldUnits.PerTile;
        float dy = (sourceY - listenerY) / (float)WorldUnits.PerTile;
        float distance = MathF.Sqrt((dx * dx) + (dy * dy));

        if (distance <= FullVolumeTiles)
        {
            volume = 1f;
        }
        else if (distance >= MaxHearingTiles)
        {
            volume = 0f;
        }
        else
        {
            float t = (distance - FullVolumeTiles) / (MaxHearingTiles - FullVolumeTiles);
            volume = 1f - t;
        }

        pan = Math.Clamp(dx / FullPanTiles, -1f, 1f);
    }

    /// <summary>
    /// Returns a small deterministic pitch offset in <c>[-spread, +spread]</c> so repeated sounds
    /// (steps, swings, hits) do not sound identical.
    /// </summary>
    /// <param name="sequence">Monotonic playback counter.</param>
    /// <param name="spread">Maximum pitch offset in 0..0.5.</param>
    public static float PitchVariation(uint sequence, float spread = 0.08f)
    {
        float clamped = Math.Clamp(spread, 0f, 0.5f);
        if (clamped <= 0f)
        {
            return 0f;
        }

        uint hash = sequence * 2654435761u;
        hash ^= hash >> 16;
        hash *= 2246822519u;
        hash ^= hash >> 13;
        float unit = (hash & 0xFFFFu) / 32767.5f - 1f;
        return unit * clamped;
    }
}
