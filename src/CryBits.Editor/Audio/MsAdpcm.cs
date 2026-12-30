using System.Buffers.Binary;

namespace CryBits.Editor.Audio;

/// <summary>Unpacks Microsoft ADPCM, the small WAV format the game also plays, to 16 bit samples.</summary>
internal static class MsAdpcm
{
    private static ReadOnlySpan<int> Adaptation =>
        [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];

    // The seven predictor pairs every encoder uses.
    private static ReadOnlySpan<int> First => [256, 512, 0, 192, 240, 460, 392];

    private static ReadOnlySpan<int> Second => [0, -256, 0, 64, 0, -208, -232];

    /// <exception cref="InvalidDataException">The data is not MS ADPCM.</exception>
    internal static byte[] Decode(ReadOnlySpan<byte> data, int channels, int blockSize)
    {
        var header = 7 * channels;
        if (blockSize <= header)
        {
            throw new InvalidDataException("The WAV file has a damaged header.");
        }

        using var pcm = new MemoryStream();
        Span<int> pair = stackalloc int[channels];
        Span<int> delta = stackalloc int[channels];
        Span<int> last = stackalloc int[channels];
        Span<int> before = stackalloc int[channels];
        for (var at = 0; at + header <= data.Length; at += blockSize)
        {
            var block = data.Slice(at, Math.Min(blockSize, data.Length - at));
            for (var channel = 0; channel < channels; channel++)
            {
                pair[channel] = block[channel];
                if (pair[channel] >= First.Length)
                {
                    throw new InvalidDataException("The WAV file is damaged.");
                }

                delta[channel] = Read(block, channels + (channel * 2));
                last[channel] = Read(block, (channels * 3) + (channel * 2));
                before[channel] = Read(block, (channels * 5) + (channel * 2));
            }

            for (var channel = 0; channel < channels; channel++)
            {
                Write(pcm, before[channel]);
            }

            for (var channel = 0; channel < channels; channel++)
            {
                Write(pcm, last[channel]);
            }

            var next = 0;
            for (var index = header * 2; index < block.Length * 2; index++)
            {
                var nibble = (index & 1) == 0 ? block[index / 2] >> 4 : block[index / 2] & 0xF;
                var predicted = ((last[next] * First[pair[next]]) + (before[next] * Second[pair[next]])) / 256;
                var sample = Math.Clamp(
                    predicted + ((nibble >= 8 ? nibble - 16 : nibble) * delta[next]),
                    short.MinValue,
                    short.MaxValue
                );
                (before[next], last[next]) = (last[next], sample);
                delta[next] = Math.Max(16, Adaptation[nibble] * delta[next] / 256);
                Write(pcm, sample);
                next = (next + 1) % channels;
            }
        }

        return pcm.ToArray();
    }

    private static short Read(ReadOnlySpan<byte> block, int at) => BinaryPrimitives.ReadInt16LittleEndian(block[at..]);

    private static void Write(MemoryStream pcm, int sample)
    {
        pcm.WriteByte((byte)sample);
        pcm.WriteByte((byte)(sample >> 8));
    }
}
