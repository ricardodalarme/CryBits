using System.Buffers;
using CryBits.Contracts.Modules.Wire;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests;

/// <summary>One message to bytes and back, through the registry the programs use.</summary>
internal static class WireTestExtensions
{
    extension<T>(T)
        where T : struct, IWireContract<T>
    {
        public static T ReadFrom(ReadOnlySpan<byte> payload)
        {
            Assert.True(MessageRegistry.TryRead(Id<T>(), payload, out object? message, out var error), error.ToString());
            return (T)message!;
        }
    }

    extension<T>(T value)
        where T : struct, IWireContract<T>
    {
        public void WriteTo(IBufferWriter<byte> writer) =>
            Assert.True(MessageRegistry.TryWrite(Id<T>(), value, writer));
    }

    private static ushort Id<T>() => MessageRegistry.Messages.First(message => message.Type == typeof(T)).Id;
}
