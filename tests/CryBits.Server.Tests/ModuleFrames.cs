using System.Buffers;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

#pragma warning disable IDE0130 // Linked into Client and EndToEnd tests; shared helper namespace.
namespace CryBits.Testing;

#pragma warning restore IDE0130

/// <summary>Writes and reads the module frames the built-in features travel in.</summary>
internal static class ModuleFrames
{
    private static readonly GameModel Model = new GameBuilder().Add<RpgShared>().Build();

    /// <summary>The envelope of one command.</summary>
    public static ModuleCommand Command<T>(uint actor, uint sequence, T command)
        where T : struct, IWireContract<T>
    {
        var find = new Find(typeof(T));
        Model.VisitCommands(find);
        return new ModuleCommand(actor, sequence, find.Number!.Value, WireContract.ToBytes(in command));
    }

    /// <summary>The envelope of one event, as the server writes it.</summary>
    public static ModuleEvent Event<T>(T sent, ulong tick = 0)
        where T : struct, IWireContract<T> =>
        new(EventNumber<T>(), 0, ModuleEventAudience.Zone, tick, WireContract.ToBytes(in sent));

    /// <summary>Whether the body of a sent message is this command.</summary>
    public static bool IsCommand<T>(byte[] body)
        where T : struct, IWireContract<T>
    {
        var find = new Find(typeof(T));
        Model.VisitCommands(find);
        return MessageRegistry.TryRead(MessageIds.ModuleCommand, body, out var message)
            && message is ModuleCommand command
            && command.Contract == find.Number;
    }

    public static T ReadCommand<T>(byte[] body)
        where T : struct, IWireContract<T>
    {
        Assert.True(IsCommand<T>(body));
        Assert.True(MessageRegistry.TryRead(MessageIds.ModuleCommand, body, out var message));
        Assert.True(WireContract.TryRead(((ModuleCommand)message!).Payload.Span, out T value));
        return value;
    }

    public static ushort EventNumber<T>()
    {
        var find = new Find(typeof(T));
        Model.VisitEvents(find);
        return find.Number!.Value;
    }

    /// <summary>Every event of one kind among the frames, in arrival order.</summary>
    public static List<T> Read<T>(IEnumerable<byte[]> frames)
        where T : struct, IWireContract<T>
    {
        var number = EventNumber<T>();
        var events = new List<T>();
        foreach (var frame in frames)
        {
            if (TryRead(frame, out var envelope) && envelope.Contract == number)
            {
                Assert.True(WireContract.TryRead(envelope.Payload.Span, out T value));
                events.Add(value);
            }
        }

        return events;
    }

    /// <summary>Whether the frame carries an event of this kind.</summary>
    public static bool Is<T>(byte[] frame) => TryRead(frame, out var envelope) && envelope.Contract == EventNumber<T>();

    private static bool TryRead(byte[] frame, out ModuleEvent envelope)
    {
        envelope = default;
        var read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
        if (!read.Success || read.Header.MessageId != MessageIds.ModuleEvent)
        {
            return false;
        }

        Assert.True(MessageRegistry.TryRead(MessageIds.ModuleEvent, read.Payload.ToArray(), out var message));
        envelope = (ModuleEvent)message!;
        return true;
    }

    private sealed class Find(Type wanted) : IContractVisitor
    {
        public ushort? Number { get; private set; }

        public void Contract<T>(string name, ushort number)
            where T : struct, IWireContract<T>
        {
            if (typeof(T) == wanted)
            {
                Number = number;
            }
        }
    }
}
