using Microsoft.Xna.Framework.Audio;
using NVorbis;

namespace CryBits.Client.Audio;

/// <summary>An Ogg Vorbis file read as the 16-bit samples the audio device takes.</summary>
/// <remarks><see cref="SoundEffect.FromStream"/> reads only WAV, so <c>.ogg</c> files are decoded here.</remarks>
public sealed class OggSound : IDisposable
{
    private readonly VorbisReader _reader;
    private readonly float[] _samples;

    private const int MinSampleRate = 8_000;
    private const int MaxSampleRate = 48_000;

    /// <summary>Opens a file.</summary>
    /// <param name="bytes">The whole <c>.ogg</c> file.</param>
    /// <exception cref="ArgumentException">The bytes are not a mono or stereo Ogg Vorbis file.</exception>
    public OggSound(byte[] bytes)
    {
        _reader = new VorbisReader(new MemoryStream(bytes, writable: false), closeOnDispose: true);
        if (_reader.Channels is < 1 or > 2)
        {
            throw new ArgumentException(
                $"The sound has {_reader.Channels} channels; mono or stereo is required.",
                nameof(bytes)
            );
        }

        if (_reader.SampleRate is < MinSampleRate or > MaxSampleRate)
        {
            throw new ArgumentException(
                $"The sound has {_reader.SampleRate} samples a second; {MinSampleRate} to {MaxSampleRate} are supported.",
                nameof(bytes)
            );
        }

        // A quarter of a second: long enough to decode between frames, short enough to start at once.
        _samples = new float[_reader.SampleRate / 4 * _reader.Channels];
    }

    /// <summary>The samples of one second, per channel.</summary>
    public int SampleRate => _reader.SampleRate;

    /// <summary>One for mono, two for stereo.</summary>
    public int Channels => _reader.Channels;

    /// <summary>Whether a file starts like an Ogg file.</summary>
    /// <param name="bytes">The file.</param>
    public static bool Matches(ReadOnlySpan<byte> bytes) => bytes.StartsWith("OggS"u8);

    /// <summary>Reads the next quarter of a second, or less at the end of the file.</summary>
    /// <param name="loop">Whether to start over at the end.</param>
    /// <returns>The samples, or an empty array at the end of a file that does not loop.</returns>
    public byte[] Read(bool loop)
    {
        var count = _reader.ReadSamples(_samples, 0, _samples.Length);
        if (count == 0 && loop)
        {
            _reader.SeekTo(0);
            count = _reader.ReadSamples(_samples, 0, _samples.Length);
        }

        var pcm = new byte[count * sizeof(short)];
        for (var index = 0; index < count; index++)
        {
            var sample = (short)Math.Clamp(_samples[index] * short.MaxValue, short.MinValue, short.MaxValue);
            pcm[index * 2] = (byte)sample;
            pcm[(index * 2) + 1] = (byte)(sample >> 8);
        }

        return pcm;
    }

    /// <summary>Decodes the whole file into a sound, for short sounds played many times.</summary>
    /// <param name="bytes">The whole <c>.ogg</c> file.</param>
    public static SoundEffect Decode(byte[] bytes)
    {
        using var sound = new OggSound(bytes);
        using var pcm = new MemoryStream();
        for (var part = sound.Read(loop: false); part.Length > 0; part = sound.Read(loop: false))
        {
            pcm.Write(part);
        }

        return new SoundEffect(pcm.ToArray(), sound.SampleRate, (AudioChannels)sound.Channels);
    }

    /// <summary>A looping instance that decodes as it plays, so a long track neither waits nor fills memory.</summary>
    /// <param name="bytes">The whole <c>.ogg</c> file.</param>
    public static SoundEffectInstance Stream(byte[] bytes)
    {
        var sound = new OggSound(bytes);
        var instance = new DynamicSoundEffectInstance(sound.SampleRate, (AudioChannels)sound.Channels);
        instance.BufferNeeded += (_, _) =>
        {
            try
            {
                sound.Fill(instance);
            }
            catch (Exception exception)
                when (exception is InvalidDataException or ArgumentException or InvalidOperationException)
            {
                // Damaged later in the file: the music stops and the game goes on.
                Console.Error.WriteLine($"A sound stopped early: {exception.Message}");
                instance.Stop();
            }
        };
        sound.Fill(instance);
        return instance;
    }

    /// <inheritdoc />
    public void Dispose() => _reader.Dispose();

    private void Fill(DynamicSoundEffectInstance instance)
    {
        while (instance.PendingBufferCount < 3 && Read(loop: true) is { Length: > 0 } part)
        {
            instance.SubmitBuffer(part);
        }
    }
}
