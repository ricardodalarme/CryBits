using System.Buffers;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Server.Replication.Snapshots;

namespace CryBits.Server.Tests;

/// <summary>Writes and reads component bodies the way the server and client do.</summary>
internal static class WireSets
{
    public static void Write<T>(this SnapshotComponentSetWriter set, in T value)
        where T : unmanaged
    {
        ClientWire<T>.Instance.Write(set.BeginBody(), in value, ulong.MaxValue);
        set.EndBody(RpgShared.Model.Components.NumberOf<T>());
    }

    public static byte[] Body<T>(T value, ulong parts = ulong.MaxValue)
        where T : unmanaged
    {
        var writer = new ArrayBufferWriter<byte>();
        ClientWire<T>.Instance.Write(writer, in value, parts);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>The changes a client that holds <paramref name="sent"/> needs.</summary>
    public static byte[] Changes<T>(T sent, T current)
        where T : unmanaged => Body(current, ClientWire<T>.Instance.Changes(in sent, in current));

    public static bool TryRead<T>(ReadOnlySpan<byte> body, out T value)
        where T : unmanaged => TryReadOver(body, default, out value);

    public static bool TryReadOver<T>(ReadOnlySpan<byte> body, T held, out T value)
        where T : unmanaged
    {
        value = held;
        return ClientWire<T>.Instance.TryRead(body, ref value);
    }
}
