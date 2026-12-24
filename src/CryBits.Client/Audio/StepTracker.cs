using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Client.Audio;

/// <summary>
/// Measures how far the local character has walked on the current map and signals each footstep.
/// </summary>
public sealed class StepTracker
{
    /// <summary>World units walked between footsteps (three-quarters of a tile).</summary>
    public const float StrideUnits = WorldUnits.PerTile * 0.75f;

    // Larger single-frame moves are teleports or warps, not footsteps.
    private const float MaxStepUnits = WorldUnits.PerTile * 2f;

    private MapId _map;
    private int _lastX;
    private int _lastY;
    private float _carried;
    private bool _hasPosition;

    /// <summary>Records the character's current placement and returns whether a footstep should sound.</summary>
    /// <param name="map">The current map.</param>
    /// <param name="x">World X coordinate.</param>
    /// <param name="y">World Y coordinate.</param>
    public bool Advance(MapId map, int x, int y)
    {
        if (map.IsEmpty)
        {
            Reset();
            return false;
        }

        if (!_hasPosition || map != _map)
        {
            _map = map;
            _lastX = x;
            _lastY = y;
            _carried = 0f;
            _hasPosition = true;
            return false;
        }

        float dx = x - _lastX;
        float dy = y - _lastY;
        _lastX = x;
        _lastY = y;

        float moved = MathF.Sqrt((dx * dx) + (dy * dy));
        if (moved <= 0f)
        {
            return false;
        }

        if (moved > MaxStepUnits)
        {
            _carried = 0f;
            return false;
        }

        _carried += moved;
        if (_carried < StrideUnits)
        {
            return false;
        }

        _carried %= StrideUnits;
        return true;
    }

    /// <summary>Clears remembered movement state.</summary>
    public void Reset()
    {
        _map = MapId.Empty;
        _carried = 0f;
        _hasPosition = false;
    }
}
