using System.Buffers;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests;

/// <summary>Bytes from anyone: every message refuses them without throwing or allocating from a claimed length.</summary>
public sealed class HostileInputTests
{
    [Fact]
    public void RandomBytes_NeverThrow()
    {
        var random = new System.Random(20261222);
        foreach (var (id, _, _) in MessageRegistry.Messages)
        {
            for (var round = 0; round < 500; round++)
            {
                var bytes = new byte[random.Next(0, 200)];
                random.NextBytes(bytes);
                _ = MessageRegistry.TryRead(id, bytes, out _, out _);
            }
        }
    }

    [Fact]
    public void ABlockLengthTheInputCannotBack_IsRefused()
    {
        var writer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.KeyframeResponse, new KeyframeResponse(Guid.Empty, 1, new byte[] { 1, 2, 3 }), writer));
        var bytes = writer.WrittenSpan.ToArray();
        bytes.AsSpan(bytes.Length - 7, 4).Fill(0xFF);

        Assert.False(MessageRegistry.TryRead(MessageIds.KeyframeResponse, bytes, out _));
    }

    [Fact]
    public void AnEnumValueNobodyNamed_IsRefused()
    {
        var writer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.Move, new Move(1, 1, 0, CryBits.Contracts.Components.MovementMode.Run), writer));
        var bytes = writer.WrittenSpan.ToArray();
        bytes[^4] = 9;

        Assert.False(MessageRegistry.TryRead(MessageIds.Move, bytes, out _));
    }
}
