// System.Net.Quic is annotated with OS platform support; the tests probe IsSupported instead.
#pragma warning disable CA1416

using System.Net.Quic;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// Reports whether the current platform can run the real QUIC integration tests.
/// </summary>
internal static class QuicTestEnvironment
{
    /// <summary>The reason every QUIC integration test reports when it cannot run.</summary>
    public const string UnsupportedReason =
        "System.Net.Quic (MsQuic) is not available on this platform or runtime; " +
        "the loopback transport tests remain mandatory.";

    /// <summary>Whether both the listener and connection APIs are usable.</summary>
    public static bool IsSupported { get; } = QuicListener.IsSupported && QuicConnection.IsSupported;

    /// <summary>Marks the calling test as skipped when QUIC is unavailable.</summary>
    public static void SkipIfUnsupported() => Assert.SkipWhen(!IsSupported, UnsupportedReason);
}
