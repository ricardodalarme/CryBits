using System.Buffers.Binary;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Diagnostics;

namespace CryBits.Content.Pipeline.Assets;

/// <summary>A processed audio payload and its normalized metadata.</summary>
/// <param name="Bytes">The stored payload.</param>
/// <param name="Metadata">The normalized metadata.</param>
internal readonly record struct ProcessedAudio(byte[] Bytes, AudioMetadata Metadata);

/// <summary>
/// Normalizes WAV audio and passes OGG through unchanged.
/// </summary>
/// <remarks>
/// <para>
/// WAV input is decoded with its declared sample format, converted to signed 16-bit PCM, limited to
/// mono or stereo, and resampled to the canonical 44.1 kHz rate with integer linear interpolation. The
/// output is a canonical 44-byte-header PCM WAV file, so the same input always produces the same bytes
/// without an encoder timestamp.
/// </para>
/// <para>
/// OGG is deliberately not decoded or transcoded: the encoded bytes are stored as authored and their
/// SHA-256 digest becomes the asset identity. The sample rate, channel count and length are read from the
/// file, so the manifest declares only loop points.
/// </para>
/// <para>
/// The sample-rate policy is fixed: one canonical rate, integer resampling, and no dithering. A future
/// rate is a compiler format change, not a per-asset option.
/// </para>
/// </remarks>
internal static class AudioProcessor
{
    /// <summary>The canonical output sample rate in hertz.</summary>
    public const int CanonicalSampleRate = 44100;

    /// <summary>Processes one audio file.</summary>
    /// <param name="path">The absolute source path.</param>
    /// <param name="audio">The authored audio metadata, if any.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The processed audio, or <see langword="null"/> when it cannot be processed.</returns>
    internal static ProcessedAudio? Process(
        string path,
        AudioRequest? audio,
        string source,
        CompileDiagnosticBag diagnostics
    )
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var extension = Path.GetExtension(path);
        if (string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase))
        {
            return ProcessWav(path, audio, source, diagnostics);
        }

        if (string.Equals(extension, ".ogg", StringComparison.OrdinalIgnoreCase))
        {
            return ProcessOgg(path, audio, source, diagnostics);
        }

        diagnostics.Error(
            CompileDiagnosticCodes.UnsupportedAsset,
            FormattableString.Invariant($"The audio extension '{extension}' is not supported; only .wav and .ogg are."),
            source,
            "Convert the file to WAV or OGG and update the manifest."
        );
        return null;
    }

    private static ProcessedAudio? ProcessWav(
        string path,
        AudioRequest? audio,
        string source,
        CompileDiagnosticBag diagnostics
    )
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.MissingAssetFile,
                "The audio file cannot be read.",
                source,
                "Check that the path is correct and the file is readable."
            );
            return null;
        }

        if (!TryParseWav(bytes, out var wav, out var error))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AudioInvalid,
                FormattableString.Invariant($"The WAV file is not usable: {error}"),
                source,
                "Re-export the file as 16-bit PCM mono or stereo WAV."
            );
            return null;
        }

        if (wav.Channels is < 1 or > 2)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AudioInvalid,
                FormattableString.Invariant($"The WAV file has {wav.Channels} channels; mono or stereo is required."),
                source,
                "Downmix the file to mono or stereo and re-export it."
            );
            return null;
        }

        if (wav.SampleRate <= 0)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AudioInvalid,
                FormattableString.Invariant($"The WAV sample rate {wav.SampleRate} is not positive."),
                source,
                "Re-export the file at a positive sample rate."
            );
            return null;
        }

        var sourceFrames = wav.Interleaved.Length / wav.Channels;
        if (sourceFrames == 0)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AudioInvalid,
                "The WAV file contains no audio frames.",
                source,
                "Re-export the file with at least one PCM frame."
            );
            return null;
        }

        var samples = Resample(wav.Interleaved, wav.Channels, wav.SampleRate);
        var frameCount = samples.Length / wav.Channels;
        if (frameCount == 0)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AudioInvalid,
                "The WAV file cannot be resampled to at least one frame.",
                source,
                "Re-export the file at a supported sample rate with at least one PCM frame."
            );
            return null;
        }

        var data = new byte[samples.Length * sizeof(short)];
        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * sizeof(short)), samples[i]);
        }

        var output = WriteWavHeader(wav.Channels, data.Length, data);
        var loopStart = audio?.LoopStart ?? 0;
        var loopEnd = audio?.LoopEnd ?? frameCount;
        if (!ValidateLoop(loopStart, loopEnd, frameCount, source, diagnostics))
        {
            return null;
        }

        var metadata = new AudioMetadata(
            CanonicalSampleRate,
            wav.Channels,
            16,
            frameCount,
            (long)frameCount * 1000 / CanonicalSampleRate,
            loopStart,
            loopEnd
        );

        return new ProcessedAudio(output, metadata);
    }

    private static ProcessedAudio? ProcessOgg(
        string path,
        AudioRequest? audio,
        string source,
        CompileDiagnosticBag diagnostics
    )
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.MissingAssetFile,
                "The audio file cannot be read.",
                source,
                "Check that the path is correct and the file is readable."
            );
            return null;
        }

        if (!TryReadVorbis(bytes, out var sampleRate, out var channels, out var frameCount))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AudioInvalid,
                "The file is not an Ogg Vorbis sound, mono or stereo, at 8,000 to 48,000 Hz.",
                source,
                "Export the file as Ogg Vorbis (not Opus) at 44,100 Hz, or convert it to WAV."
            );
            return null;
        }

        var loopStart = audio?.LoopStart ?? 0;
        var loopEnd = audio?.LoopEnd ?? frameCount;
        if (!ValidateLoop(loopStart, loopEnd, frameCount, source, diagnostics))
        {
            return null;
        }

        var metadata = new AudioMetadata(
            sampleRate,
            channels,
            0,
            frameCount,
            (long)frameCount * 1000 / sampleRate,
            loopStart,
            loopEnd
        );

        return new ProcessedAudio(bytes, metadata);
    }

    // The first page holds the Vorbis identification packet; the position stored in the last page is the
    // length in frames.
    private static bool TryReadVorbis(
        ReadOnlySpan<byte> bytes,
        out int sampleRate,
        out int channels,
        out int frameCount
    )
    {
        sampleRate = channels = frameCount = 0;
        if (bytes.Length < 27 || !bytes.StartsWith("OggS"u8))
        {
            return false;
        }

        var packet = 27 + bytes[26];
        if (bytes.Length < packet + 16 || !bytes[packet..].StartsWith("\u0001vorbis"u8))
        {
            return false;
        }

        channels = bytes[packet + 11];
        var rate = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(packet + 12)..]);
        var last = bytes.LastIndexOf("OggS"u8);
        if (channels is < 1 or > 2 || rate is < 8_000 or > 48_000 || last + 14 > bytes.Length)
        {
            return false;
        }

        var frames = BinaryPrimitives.ReadInt64LittleEndian(bytes[(last + 6)..]);
        if (frames is <= 0 or > int.MaxValue)
        {
            return false;
        }

        sampleRate = (int)rate;
        frameCount = (int)frames;
        return true;
    }

    private static bool ValidateLoop(
        long loopStart,
        long loopEnd,
        int frameCount,
        string source,
        CompileDiagnosticBag diagnostics
    )
    {
        if (loopStart < 0 || loopEnd < loopStart || loopEnd > frameCount)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AudioInvalid,
                FormattableString.Invariant(
                    $"The loop range {loopStart}..{loopEnd} is outside the {frameCount}-frame payload."
                ),
                source,
                "Set 0 <= loopStart <= loopEnd <= frame count, or omit the loop fields."
            );
            return false;
        }

        return true;
    }

    private static short[] Resample(short[] samples, int channels, int sampleRate)
    {
        if (sampleRate == CanonicalSampleRate)
        {
            return samples;
        }

        var frameCount = samples.Length / channels;
        if (frameCount <= 0)
        {
            // An empty source has nothing to interpolate; the caller rejects it before this point.
            return [];
        }

        var outputFrames = (int)((long)frameCount * CanonicalSampleRate / sampleRate);
        if (outputFrames <= 0)
        {
            outputFrames = 1;
        }

        var output = new short[outputFrames * channels];
        for (var frame = 0; frame < outputFrames; frame++)
        {
            var numerator = (long)frame * sampleRate;
            var sourceFrame = (int)(numerator / CanonicalSampleRate);
            var remainder = (int)(numerator % CanonicalSampleRate);
            var nextFrame = Math.Min(sourceFrame + 1, frameCount - 1);

            for (var channel = 0; channel < channels; channel++)
            {
                var current = samples[(sourceFrame * channels) + channel];
                var next = samples[(nextFrame * channels) + channel];
                var interpolated = ((long)current * (CanonicalSampleRate - remainder)) + ((long)next * remainder);
                output[(frame * channels) + channel] = (short)(interpolated / CanonicalSampleRate);
            }
        }

        return output;
    }

    /// <summary>Parses a RIFF/WAVE file into interleaved 16-bit samples.</summary>
    /// <param name="bytes">The file bytes.</param>
    /// <param name="wav">The parsed audio.</param>
    /// <param name="error">The parse failure when unsuccessful.</param>
    /// <returns><see langword="true"/> when the file parsed.</returns>
    internal static bool TryParseWav(ReadOnlySpan<byte> bytes, out ParsedWav wav, out string? error)
    {
        wav = default;
        error = null;

        if (bytes.Length < 12 || !bytes[..4].SequenceEqual("RIFF"u8) || !bytes[8..12].SequenceEqual("WAVE"u8))
        {
            error = "the RIFF/WAVE header is missing.";
            return false;
        }

        var offset = 12;
        var channels = 0;
        var sampleRate = 0;
        var bitsPerSample = 0;
        var format = 0;
        ReadOnlySpan<byte> data = default;
        var foundFormat = false;
        var foundData = false;

        while (offset + 8 <= bytes.Length)
        {
            var id = bytes.Slice(offset, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(offset + 4)..]);
            var body = offset + 8;
            if (size > int.MaxValue || body + size > bytes.Length)
            {
                error = "a RIFF chunk overruns the file.";
                return false;
            }

            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16)
                {
                    error = "the fmt chunk is too short.";
                    return false;
                }

                format = BinaryPrimitives.ReadUInt16LittleEndian(bytes[body..]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(body + 2)..]);
                sampleRate = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[(body + 4)..]));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(body + 14)..]);
                if (format == 0xFFFE && size >= 40)
                {
                    format = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(body + 24)..]);
                }

                foundFormat = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                data = bytes.Slice(body, checked((int)size));
                foundData = true;
            }

            offset = body + checked((int)size);
            if ((size & 1) != 0 && offset < bytes.Length)
            {
                offset++;
            }
        }

        if (!foundFormat || !foundData)
        {
            error = "the fmt or data chunk is missing.";
            return false;
        }

        if (format is not (1 or 3))
        {
            error = FormattableString.Invariant($"the sample format {format} is not PCM or IEEE float.");
            return false;
        }

        if (format == 3 && bitsPerSample != 32)
        {
            error = FormattableString.Invariant(
                $"the IEEE float format requires a 32-bit sample, not {bitsPerSample} bits."
            );
            return false;
        }

        if (channels is < 1 or > 2)
        {
            error = FormattableString.Invariant($"the channel count {channels} is not mono or stereo.");
            return false;
        }

        var bytesPerSample = bitsPerSample / 8;
        if (bytesPerSample is < 1 or > 4 || data.Length % (bytesPerSample * channels) != 0)
        {
            error = "the data chunk length does not match the sample format.";
            return false;
        }

        var sampleCount = data.Length / bytesPerSample;
        var samples = new short[sampleCount];
        for (var i = 0; i < sampleCount; i++)
        {
            var sample = data.Slice(i * bytesPerSample, bytesPerSample);
            samples[i] =
                format == 3
                    ? FloatToPcm16(BinaryPrimitives.ReadSingleLittleEndian(sample))
                    : PcmToPcm16(sample, bitsPerSample);
        }

        wav = new ParsedWav(channels, sampleRate, bitsPerSample, samples);
        return true;
    }

    private static short PcmToPcm16(ReadOnlySpan<byte> sample, int bitsPerSample) =>
        bitsPerSample switch
        {
            8 => (short)((sample[0] - 128) << 8),
            16 => BinaryPrimitives.ReadInt16LittleEndian(sample),
            24 => (short)(((sample[2] << 24) | (sample[1] << 16) | (sample[0] << 8)) >> 16),
            32 => (short)(BinaryPrimitives.ReadInt32LittleEndian(sample) >> 16),
            _ => 0,
        };

    private static short FloatToPcm16(float value)
    {
        var scaled = value * short.MaxValue;
        if (scaled >= short.MaxValue)
        {
            return short.MaxValue;
        }

        if (scaled <= short.MinValue)
        {
            return short.MinValue;
        }

        return (short)MathF.Round(scaled, MidpointRounding.ToEven);
    }

    private static byte[] WriteWavHeader(int channels, int dataLength, byte[] data)
    {
        var output = new byte[44 + data.Length];
        var span = output.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], checked((uint)(36 + data.Length)));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], checked((ushort)channels));
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], CanonicalSampleRate);
        var blockAlign = checked((ushort)(channels * sizeof(short)));
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], checked((uint)(CanonicalSampleRate * blockAlign)));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], checked((uint)dataLength));
        data.CopyTo(span[44..]);
        return output;
    }

    /// <summary>A parsed WAV payload.</summary>
    /// <param name="Channels">The channel count.</param>
    /// <param name="SampleRate">The source sample rate.</param>
    /// <param name="BitsPerSample">The source bit depth.</param>
    /// <param name="Interleaved">The interleaved 16-bit samples.</param>
    internal readonly record struct ParsedWav(int Channels, int SampleRate, int BitsPerSample, short[] Interleaved);
}
