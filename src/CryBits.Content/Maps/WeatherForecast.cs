using CryBits.Core.Ids;

namespace CryBits.Content.Maps;

/// <summary>
/// Says whether a map's weather is there at a moment of the world. It is a pure function of the map and
/// the world tick, so every program that knows both agrees without a message.
/// </summary>
public static class WeatherForecast
{
    /// <summary>How many ticks the sky keeps one mind: three minutes at thirty ticks a second.</summary>
    public const ulong PeriodTicks = 5400;

    /// <summary>Whether the weather of a map is there.</summary>
    /// <param name="map">The map.</param>
    /// <param name="environment">The map's settings.</param>
    /// <param name="worldTick">The tick of the world.</param>
    /// <returns><see langword="true"/> when the map has a weather and it is its turn.</returns>
    public static bool Falls(MapId map, MapEnvironment environment, ulong worldTick)
    {
        if (environment.Weather is null || environment.Indoors)
        {
            return false;
        }

        return environment.WeatherChance >= 100
            || Roll(map, worldTick / PeriodTicks) % 100 < (ulong)Math.Max(0, environment.WeatherChance);
    }

    // FNV-1a over the map and the period, then mixed so that neighbouring periods differ.
    private static ulong Roll(MapId map, ulong period)
    {
        Span<byte> bytes = stackalloc byte[24];
        map.Value.TryWriteBytes(bytes, bigEndian: true, out _);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes[16..], period);
        var hash = 14695981039346656037UL;
        foreach (var value in bytes)
        {
            hash = (hash ^ value) * 1099511628211UL;
        }

        hash ^= hash >> 29;
        hash *= 0xbf58476d1ce4e5b9UL;
        return hash ^ (hash >> 32);
    }
}
