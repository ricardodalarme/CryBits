using System.Buffers;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests;

/// <summary>Bytes from anyone: every message refuses them without throwing or allocating from a claimed length.</summary>
public sealed class HostileInputTests
{
    [Fact]
    public void RandomBytes_NeverThrow()
    {
        var random = new Random(20261222);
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
        Assert.True(
            MessageRegistry.TryWrite(
                MessageIds.KeyframeResponse,
                new KeyframeResponse(Guid.Empty, 1, new byte[] { 1, 2, 3 }),
                writer
            )
        );
        var bytes = writer.WrittenSpan.ToArray();
        bytes.AsSpan(bytes.Length - 7, 4).Fill(0xFF);

        Assert.False(MessageRegistry.TryRead(MessageIds.KeyframeResponse, bytes, out _));
    }

    [Fact]
    public void AnEnumValueNobodyNamed_IsRefused()
    {
        var writer = new ArrayBufferWriter<byte>();
        Assert.True(
            MessageRegistry.TryWrite(MessageIds.Move, new Move(1, 1, 0, Contracts.Movement.MovementMode.Run), writer)
        );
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
        var bytes = WireContract.ToBytes(new DamageDealtEvent(default, default, 3, true, default));
        var other = WireContract.ToBytes(new DamageDealtEvent(default, default, 3, false, default));
        var flag = Enumerable.Range(0, bytes.Length).Single(index => bytes[index] != other[index]);
        bytes[flag] = 2;

        Assert.False(WireContract.TryRead<DamageDealtEvent>(bytes, out _));
    }

    [Fact]
    public void APresenceByteThatIsNeitherZeroNorOne_IsRefused()
    {
        var bytes = WireContract.ToBytes(new EntityDiedEvent(default, new EntityHandle(2, 1), default));
        var other = WireContract.ToBytes(new EntityDiedEvent(default, null, default));
        var presence = Enumerable.Range(0, other.Length).First(index => bytes[index] != other[index]);
        bytes[presence] = 2;

        Assert.False(WireContract.TryRead<EntityDiedEvent>(bytes, out _));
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
