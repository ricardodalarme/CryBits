using System.Runtime.InteropServices;
using Al = CryBits.Editor.Audio.OpenAlNative;

namespace CryBits.Editor.Audio;

/// <summary><see cref="IAudioOutput"/> on OpenAL Soft. The device is opened at the first sound.</summary>
internal sealed class OpenAlOutput : IAudioOutput
{
    private IntPtr _device;
    private IntPtr _context;
    private uint _source;
    private uint _buffer;

    public bool IsPlaying
    {
        get
        {
            if (_source == 0)
            {
                return false;
            }

            Al.alGetSourcei(_source, Al.SourceState, out var state);
            return state == Al.Playing;
        }
    }

    public TimeSpan Position
    {
        get
        {
            if (_source == 0)
            {
                return TimeSpan.Zero;
            }

            Al.alGetSourcef(_source, Al.SecondsOffset, out var seconds);
            return TimeSpan.FromSeconds(seconds);
        }
        set
        {
            if (_source != 0)
            {
                Al.alSourcef(_source, Al.SecondsOffset, (float)value.TotalSeconds);
            }
        }
    }

    public double Volume
    {
        get;
        set
        {
            field = Math.Clamp(value, 0, 1);
            if (_source != 0)
            {
                Al.alSourcef(_source, Al.Gain, (float)field);
            }
        }
    } = 1;

    public void Play(PcmSound sound)
    {
        Open();
        Unload();
        // Forgets what was left from before.
        _ = Al.alGetError();
        Al.alGenBuffers(1, out _buffer);
        var format =
            sound.Channels == 1
                ? sound.Bits == 8
                    ? Al.Mono8
                    : Al.Mono16
                : sound.Bits == 8
                    ? Al.Stereo8
                    : Al.Stereo16;
        var samples = ImmutableCollectionsMarshal.AsArray(sound.Samples)!;
        Al.alBufferData(_buffer, format, samples, samples.Length, sound.Rate);
        if (Al.alGetError() != Al.NoError)
        {
            throw new InvalidOperationException("The sound could not be loaded on this computer.");
        }

        Al.alSourcei(_source, Al.Buffer, (int)_buffer);
        Al.alSourcef(_source, Al.Gain, (float)Volume);
        Al.alSourcePlay(_source);
    }

    public void Stop()
    {
        if (_source != 0)
        {
            Al.alSourceStop(_source);
        }
    }

    public void Dispose()
    {
        if (_context == IntPtr.Zero)
        {
            return;
        }

        Unload();
        Al.alDeleteSources(1, in _source);
        Al.alcMakeContextCurrent(IntPtr.Zero);
        Al.alcDestroyContext(_context);
        Al.alcCloseDevice(_device);
        (_source, _context, _device) = (0, IntPtr.Zero, IntPtr.Zero);
    }

    private void Open()
    {
        if (_context != IntPtr.Zero)
        {
            return;
        }

        const string Missing = "This computer has no way to play sounds right now.";
        try
        {
            _device = Al.alcOpenDevice(IntPtr.Zero);
        }
        catch (DllNotFoundException exception)
        {
            throw new InvalidOperationException(Missing, exception);
        }

        if (_device == IntPtr.Zero)
        {
            throw new InvalidOperationException(Missing);
        }

        _context = Al.alcCreateContext(_device, IntPtr.Zero);
        if (_context == IntPtr.Zero || Al.alcMakeContextCurrent(_context) == 0)
        {
            Al.alcCloseDevice(_device);
            (_context, _device) = (IntPtr.Zero, IntPtr.Zero);
            throw new InvalidOperationException(Missing);
        }

        Al.alGenSources(1, out _source);
    }

    private void Unload()
    {
        if (_buffer == 0)
        {
            return;
        }

        Al.alSourceStop(_source);
        Al.alSourcei(_source, Al.Buffer, 0);
        Al.alDeleteBuffers(1, in _buffer);
        _buffer = 0;
    }
}
