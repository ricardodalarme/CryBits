using System.Runtime.InteropServices;

namespace CryBits.Editor.Audio;

/// <summary>The few calls of OpenAL the editor needs.</summary>
internal static class OpenAlNative
{
    private const string Library = "openal";

    internal const int NoError = 0;
    internal const int Gain = 0x100A;
    internal const int SourceState = 0x1010;
    internal const int Playing = 0x1012;
    internal const int Buffer = 0x1009;
    internal const int SecondsOffset = 0x1024;
    internal const int Mono8 = 0x1100;
    internal const int Mono16 = 0x1101;
    internal const int Stereo8 = 0x1102;
    internal const int Stereo16 = 0x1103;

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr alcOpenDevice(IntPtr name);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr alcCreateContext(IntPtr device, IntPtr attributes);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern byte alcMakeContextCurrent(IntPtr context);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alcDestroyContext(IntPtr context);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern byte alcCloseDevice(IntPtr device);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int alGetError();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alGenSources(int count, out uint source);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alDeleteSources(int count, in uint source);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alGenBuffers(int count, out uint buffer);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alDeleteBuffers(int count, in uint buffer);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alBufferData(uint buffer, int format, byte[] data, int size, int rate);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alSourcei(uint source, int parameter, int value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alSourcef(uint source, int parameter, float value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alGetSourcei(uint source, int parameter, out int value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alGetSourcef(uint source, int parameter, out float value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alSourcePlay(uint source);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void alSourceStop(uint source);
}
