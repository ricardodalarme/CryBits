using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using NVorbis;

namespace CryBits.Editor.Audio;

/// <summary>A decoded sound: 8 or 16 bit samples, mono or stereo.</summary>
/// <param name="Samples">The samples, interleaved and little-endian.</param>
/// <param name="Channels">One or two.</param>
/// <param name="Rate">Samples a second, for each channel.</param>
/// <param name="Bits">8 or 16.</param>
public sealed record PcmSound(ImmutableArray<byte> Samples, int Channels, int Rate, int Bits)
{
    // A ten minute stereo track is about 100 MB; anything larger is not a game sound.
    private const int MaxBytes = 256 * 1024 * 1024;

    /// <summary>How long it plays.</summary>
    public TimeSpan Length => TimeSpan.FromSeconds((double)Samples.Length / (Rate * Channels * (Bits / 8)));

    /// <summary>Reads a <c>.wav</c> or <c>.ogg</c> file, told apart by its first bytes.</summary>
    /// <param name="file">The whole file.</param>
    /// <exception cref="InvalidDataException">The file cannot be played.</exception>
    public static PcmSound Decode(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.AsSpan().StartsWith("OggS"u8))
        {
            return Ogg(file);
        }

        if (file.Length > 12 && file.AsSpan().StartsWith("RIFF"u8) && file.AsSpan(8).StartsWith("WAVE"u8))
        {
            return Wave(file);
        }

        throw new InvalidDataException("This is not a WAV or Ogg file.");
    }

    // The array is new and nobody else holds it.
    private static ImmutableArray<byte> Frozen(byte[] samples) => ImmutableCollectionsMarshal.AsImmutableArray(samples);

    private static PcmSound Ogg(byte[] file)
    {
        try
        {
            using var reader = new VorbisReader(new MemoryStream(file, writable: false), closeOnDispose: true);
            Check(reader.Channels, reader.SampleRate);
            var samples = new float[reader.SampleRate * reader.Channels];
            using var pcm = new MemoryStream();
            var part = new byte[samples.Length * sizeof(short)];
            for (var count = reader.ReadSamples(samples, 0, samples.Length); count > 0; )
            {
                for (var index = 0; index < count; index++)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(part.AsSpan(index * 2), ToShort(samples[index]));
                }

                pcm.Write(part, 0, count * 2);
                if (pcm.Length > MaxBytes)
                {
                    throw new InvalidDataException("The sound is too long to play here.");
                }

                count = reader.ReadSamples(samples, 0, samples.Length);
            }

            return new PcmSound(Frozen(pcm.ToArray()), reader.Channels, reader.SampleRate, 16);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("This is not an Ogg Vorbis sound.", exception);
        }
    }

    private static PcmSound Wave(byte[] file)
    {
        var (format, channels, rate, block, bits) = (0, 0, 0, 0, 0);
        for (var at = 12; at + 8 <= file.Length; )
        {
            var id = file.AsSpan(at, 4);
            var size = (int)
                Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4)), (uint)(file.Length - at - 8));
            var body = file.AsSpan(at + 8, size);
            if (id.SequenceEqual("fmt "u8) && size >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                block = BinaryPrimitives.ReadUInt16LittleEndian(body[12..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                // The extensible header keeps the real format in its sub-format identity.
                if (format == 0xFFFE && size >= 26)
                {
                    format = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
                }
            }
            else if (id.SequenceEqual("data"u8))
            {
                Check(channels, rate);
                return (format, bits) switch
                {
                    (1, 8 or 16) => new PcmSound(Frozen(body.ToArray()), channels, rate, bits),
                    (3, 32) => new PcmSound(Frozen(FromFloat(body)), channels, rate, 16),
                    (2, 4) => new PcmSound(Frozen(MsAdpcm.Decode(body, channels, block)), channels, rate, 16),
                    _ => throw new InvalidDataException(
                        "The editor plays 8 or 16 bit, floating point and MS ADPCM WAV files. This one is stored another way."
                    ),
                };
            }

            // Chunks start on even bytes.
            at += 8 + size + (size & 1);
        }

        throw new InvalidDataException("The WAV file has no sound in it.");
    }

    private static byte[] FromFloat(ReadOnlySpan<byte> body)
    {
        var pcm = new byte[body.Length / 4 * 2];
        for (var index = 0; index < pcm.Length / 2; index++)
        {
            var sample = BinaryPrimitives.ReadSingleLittleEndian(body[(index * 4)..]);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(index * 2), ToShort(sample));
        }

        return pcm;
    }

    private static short ToShort(float sample) =>
        (short)Math.Clamp(sample * short.MaxValue, short.MinValue, short.MaxValue);

    private static void Check(int channels, int rate)
    {
        if (channels is < 1 or > 2 || rate is < 8000 or > 192_000)
        {
            throw new InvalidDataException("Only mono and stereo sounds of 8 to 192 kHz can be played.");
        }
    }
}
