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

    [Fact]
    public void TextThatIsNotUtf8_IsRefused()
    {
        var bytes = Valid(MessageIds.Register, new Register("ab", "cd"));
        bytes[2] = 0xFF;

        Assert.False(MessageRegistry.TryRead(MessageIds.Register, bytes, out _));
    }

    [Fact]
    public void ABoolThatIsNeitherZeroNorOne_IsRefused()
    {
        var bytes = Valid(MessageIds.DamageDealt, new DamageDealt(1, 2, 3, true, 4));
        Assert.Equal(1, bytes[12]);
        bytes[12] = 2;

        Assert.False(MessageRegistry.TryRead(MessageIds.DamageDealt, bytes, out _));
    }

    [Fact]
    public void APresenceByteThatIsNeitherZeroNorOne_IsRefused()
    {
        var bytes = Valid(MessageIds.EntityDied, new EntityDied(1, 2u, 3));
        Assert.Equal(1, bytes[4]);
        bytes[4] = 2;

        Assert.False(MessageRegistry.TryRead(MessageIds.EntityDied, bytes, out _));
    }

    private static byte[] Valid(ushort id, object message)
    {
        var writer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(id, message, writer));
        var bytes = writer.WrittenSpan.ToArray();
        Assert.True(MessageRegistry.TryRead(id, bytes, out _));
        return bytes;
    }
}
