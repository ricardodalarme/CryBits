namespace CryBits.Rendering;

// What the air of the world is drawn with: repeatable scatter and whole art pixels.
internal static class ArtMath
{
    /// <summary>A number that looks random and is always the same for the same input.</summary>
    public static uint Scramble(uint value)
    {
        value = (value + 1u) * 0x9E3779B1u;
        value ^= value >> 16;
        value *= 0x85EBCA6Bu;
        return value ^ (value >> 13);
    }

    /// <summary>Brings a value into <c>0..span</c>.</summary>
    public static long Wrap(long value, long span)
    {
        var rest = value % span;
        return rest < 0 ? rest + span : rest;
    }

    /// <summary>The start of the art pixel a world unit falls in.</summary>
    public static int Snap(long units, int pixel) => (int)((units >= 0 ? units / pixel : ~(~units / pixel)) * pixel);
}
