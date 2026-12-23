using System.Buffers;
using System.Collections.Immutable;
using BenchmarkDotNet.Attributes;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules.Wire;
using CryBits.Networking.Messages;
using NewMove = CryBits.Networking.Messages.Move;

namespace CryBits.Benchmarks.Micro;

/// <summary>
/// The generated C# message codec against the old <c>.cbs</c>-emitter codec from pre-<c>9b0d066c</c>.
/// </summary>
/// <remarks>
/// Both sides encode into the same reusable <see cref="ArrayBufferWriter{T}"/> and decode the same payload
/// shape. The encode results are the encoded payload size in bytes; decode results are a checksum of the
/// decoded fields so the call cannot be removed. Run in Release:
/// <c>dotnet run -c Release --project benchmarks/CryBits.Benchmarks -- --micro --filter '*MessageBenchmarks*'</c>.
/// </remarks>
[InProcess]
[MemoryDiagnoser]
public class MessageBenchmarks
{
    private readonly ArrayBufferWriter<byte> _buffer = new(1024);

    private NewMove _newMove;
    private LegacyMove _legacyMove;
    private byte[] _newMoveBytes = [];
    private byte[] _legacyMoveBytes = [];

    private Chat _newChat;
    private LegacyChat _legacyChat;
    private byte[] _newChatBytes = [];
    private byte[] _legacyChatBytes = [];

    private AuthResult _newAuthResult;
    private LegacyAuthResult _legacyAuthResult;
    private byte[] _newAuthResultBytes = [];
    private byte[] _legacyAuthResultBytes = [];

    /// <summary>Builds the sample payloads and checks both codecs round-trip their own bytes.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _newMove = new NewMove(7, 42, 17, MovementMode.Run);
        _legacyMove = new LegacyMove(7, 42, 17, LegacyMovementMode.Run);
        _newMoveBytes = EncodeNew(in _newMove);
        _legacyMoveBytes = EncodeLegacy(_legacyMove);
        if (!WireContract.TryRead<NewMove>(_newMoveBytes, out var newMove) || newMove != _newMove)
        {
            throw new InvalidOperationException("The new Move codec did not round-trip.");
        }

        if (_newMoveBytes.Length != 13 || _legacyMoveBytes.Length != 10)
        {
            throw new InvalidOperationException("The Move layouts changed; update the documented sizes.");
        }

        _newChat = new Chat(7, 43, ChatChannel.Party, "olá, this is a sample chat line that travels over the wire", "target");
        _legacyChat = new LegacyChat(7, 43, LegacyChatChannel.Party, _newChat.Message, _newChat.TargetName);
        _newChatBytes = EncodeNew(in _newChat);
        _legacyChatBytes = EncodeLegacy(_legacyChat);
        if (!WireContract.TryRead<Chat>(_newChatBytes, out var newChat) || newChat != _newChat)
        {
            throw new InvalidOperationException("The new Chat codec did not round-trip.");
        }

        if (_newChatBytes.Length != 81 || _legacyChatBytes.Length != 78)
        {
            throw new InvalidOperationException("The Chat layouts changed; update the documented sizes.");
        }

        var characters = ImmutableArray.CreateBuilder<CharacterSummary>(8);
        var legacyCharacters = new LegacyCharacterSummary[8];
        for (var index = 0; index < 8; index++)
        {
            var id = new Guid(index + 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);
            var classId = new Guid(index + 9, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);
            var name = "Hero" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var level = (ushort)(10 + index);
            characters.Add(new CharacterSummary(id, name, classId, level));
            legacyCharacters[index] = new LegacyCharacterSummary(id, name, classId, level);
        }

        _newAuthResult = new AuthResult(new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11), characters.ToImmutable(), 0);
        _legacyAuthResult = new LegacyAuthResult(_newAuthResult.AccountId, legacyCharacters, 0);
        _newAuthResultBytes = EncodeNew(in _newAuthResult);
        _legacyAuthResultBytes = EncodeLegacy(_legacyAuthResult);
        if (!WireContract.TryRead<AuthResult>(_newAuthResultBytes, out var newAuth))
        {
            throw new InvalidOperationException("The new AuthResult codec did not decode.");
        }

        var decodedLegacy = LegacyAuthResult.ReadFrom(_legacyAuthResultBytes);
        if (decodedLegacy.Characters.Length != 8 || decodedLegacy.Characters[7].Name != "Hero7")
        {
            throw new InvalidOperationException("The legacy AuthResult codec did not decode.");
        }

        if (_newAuthResultBytes.Length != 348 || _legacyAuthResultBytes.Length != 362)
        {
            throw new InvalidOperationException("The AuthResult layouts changed; update the documented sizes.");
        }
    }

    /// <summary>Encodes the new generated Move message.</summary>
    /// <returns>The encoded size in bytes.</returns>
    [Benchmark]
    public int Move_Encode_New()
    {
        _buffer.ResetWrittenCount();
        var writer = new WireWriter(_buffer);
        NewMove.Write(ref writer, in _newMove);
        return _buffer.WrittenCount;
    }

    /// <summary>Encodes the old generated Move message.</summary>
    /// <returns>The encoded size in bytes.</returns>
    [Benchmark]
    public int Move_Encode_Old()
    {
        _buffer.ResetWrittenCount();
        _legacyMove.WriteTo(_buffer);
        return _buffer.WrittenCount;
    }

    /// <summary>Decodes the new generated Move message.</summary>
    /// <returns>A checksum of the decoded fields.</returns>
    [Benchmark]
    public int Move_Decode_New()
    {
        if (!WireContract.TryRead<NewMove>(_newMoveBytes, out var value))
        {
            return -1;
        }

        return (int)(value.Actor ^ value.Sequence) + value.Heading + (int)value.Mode;
    }

    /// <summary>Decodes the old generated Move message.</summary>
    /// <returns>A checksum of the decoded fields.</returns>
    [Benchmark]
    public int Move_Decode_Old()
    {
        LegacyMove value = LegacyMove.ReadFrom(_legacyMoveBytes);
        return (int)(value.Actor ^ value.Sequence) + value.Heading + (int)value.Mode;
    }

    /// <summary>Encodes the new generated Chat message.</summary>
    /// <returns>The encoded size in bytes.</returns>
    [Benchmark]
    public int Chat_Encode_New()
    {
        _buffer.ResetWrittenCount();
        var writer = new WireWriter(_buffer);
        Chat.Write(ref writer, in _newChat);
        return _buffer.WrittenCount;
    }

    /// <summary>Encodes the old generated Chat message.</summary>
    /// <returns>The encoded size in bytes.</returns>
    [Benchmark]
    public int Chat_Encode_Old()
    {
        _buffer.ResetWrittenCount();
        _legacyChat.WriteTo(_buffer);
        return _buffer.WrittenCount;
    }

    /// <summary>Decodes the new generated Chat message.</summary>
    /// <returns>A checksum of the decoded fields.</returns>
    [Benchmark]
    public int Chat_Decode_New()
    {
        if (!WireContract.TryRead<Chat>(_newChatBytes, out var value))
        {
            return -1;
        }

        return value.Message.Length + value.TargetName.Length + (int)value.Channel;
    }

    /// <summary>Decodes the old generated Chat message.</summary>
    /// <returns>A checksum of the decoded fields.</returns>
    [Benchmark]
    public int Chat_Decode_Old()
    {
        LegacyChat value = LegacyChat.ReadFrom(_legacyChatBytes);
        return value.Message.Length + value.TargetName.Length + (int)value.Channel;
    }

    /// <summary>Encodes the new generated AuthResult message.</summary>
    /// <returns>The encoded size in bytes.</returns>
    [Benchmark]
    public int AuthResult_Encode_New()
    {
        _buffer.ResetWrittenCount();
        var writer = new WireWriter(_buffer);
        AuthResult.Write(ref writer, in _newAuthResult);
        return _buffer.WrittenCount;
    }

    /// <summary>Encodes the old generated AuthResult message.</summary>
    /// <returns>The encoded size in bytes.</returns>
    [Benchmark]
    public int AuthResult_Encode_Old()
    {
        _buffer.ResetWrittenCount();
        _legacyAuthResult.WriteTo(_buffer);
        return _buffer.WrittenCount;
    }

    /// <summary>Decodes the new generated AuthResult message.</summary>
    /// <returns>A checksum of the decoded fields.</returns>
    [Benchmark]
    public int AuthResult_Decode_New()
    {
        if (!WireContract.TryRead<AuthResult>(_newAuthResultBytes, out var value))
        {
            return -1;
        }

        return value.Characters.Length * 100 + value.Characters[7].Name.Length + value.ErrorCode;
    }

    /// <summary>Decodes the old generated AuthResult message.</summary>
    /// <returns>A checksum of the decoded fields.</returns>
    [Benchmark]
    public int AuthResult_Decode_Old()
    {
        LegacyAuthResult value = LegacyAuthResult.ReadFrom(_legacyAuthResultBytes);
        return value.Characters.Length * 100 + value.Characters[7].Name.Length + value.ErrorCode;
    }

    private byte[] EncodeNew<T>(in T value)
        where T : struct, IWireContract<T>
    {
        _buffer.ResetWrittenCount();
        var writer = new WireWriter(_buffer);
        T.Write(ref writer, in value);
        return _buffer.WrittenSpan.ToArray();
    }

    private byte[] EncodeLegacy(LegacyMove value)
    {
        _buffer.ResetWrittenCount();
        value.WriteTo(_buffer);
        return _buffer.WrittenSpan.ToArray();
    }

    private byte[] EncodeLegacy(LegacyChat value)
    {
        _buffer.ResetWrittenCount();
        value.WriteTo(_buffer);
        return _buffer.WrittenSpan.ToArray();
    }

    private byte[] EncodeLegacy(LegacyAuthResult value)
    {
        _buffer.ResetWrittenCount();
        value.WriteTo(_buffer);
        return _buffer.WrittenSpan.ToArray();
    }
}
