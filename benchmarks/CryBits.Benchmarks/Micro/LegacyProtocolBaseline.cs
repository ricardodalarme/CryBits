using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace CryBits.Benchmarks.Micro;

/// <summary>
/// The codec shape the deleted <c>.cbs</c> emitter produced at commit <c>d3ab6ce9</c> (pre-<c>9b0d066c</c>).
/// </summary>
/// <remarks>
/// <para>
/// This is the baseline for <see cref="MessageBenchmarks"/>. It is not product code: the old emitter, schema
/// parser and generated types were deleted when every message moved to C#. The helper class and the three
/// payloads below mirror that emitter's output for the same wire layouts so size, time and allocation can be
/// compared on the same machine.
/// </para>
/// <para>
/// Notable old behaviour kept on purpose: fixed arrays always write and allocate all slots, strings carry a
/// 32-bit byte count, enums are narrowed to <see cref="byte"/> when their values fit, and a malformed payload
/// throws <see cref="LegacyProtocolDecodeException"/>.
/// </para>
/// </remarks>
internal static class LegacyProtocol
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const int GuidSize = 16;

    internal static void WriteU16(IBufferWriter<byte> writer, ushort value)
    {
        var destination = writer.GetSpan(2);
        BinaryPrimitives.WriteUInt16LittleEndian(destination, value);
        writer.Advance(2);
    }

    internal static ushort ReadU16(ref ReadOnlySpan<byte> cursor)
    {
        Ensure(cursor, 2);
        var value = BinaryPrimitives.ReadUInt16LittleEndian(cursor);
        cursor = cursor[2..];
        return value;
    }

    internal static void WriteU32(IBufferWriter<byte> writer, uint value)
    {
        var destination = writer.GetSpan(4);
        BinaryPrimitives.WriteUInt32LittleEndian(destination, value);
        writer.Advance(4);
    }

    internal static uint ReadU32(ref ReadOnlySpan<byte> cursor)
    {
        Ensure(cursor, 4);
        var value = BinaryPrimitives.ReadUInt32LittleEndian(cursor);
        cursor = cursor[4..];
        return value;
    }

    internal static void WriteU64(IBufferWriter<byte> writer, ulong value)
    {
        var destination = writer.GetSpan(8);
        BinaryPrimitives.WriteUInt64LittleEndian(destination, value);
        writer.Advance(8);
    }

    internal static ulong ReadU64(ref ReadOnlySpan<byte> cursor)
    {
        Ensure(cursor, 8);
        var value = BinaryPrimitives.ReadUInt64LittleEndian(cursor);
        cursor = cursor[8..];
        return value;
    }

    internal static void WriteU8(IBufferWriter<byte> writer, byte value)
    {
        var destination = writer.GetSpan(1);
        destination[0] = value;
        writer.Advance(1);
    }

    internal static byte ReadU8(ref ReadOnlySpan<byte> cursor)
    {
        Ensure(cursor, 1);
        var value = cursor[0];
        cursor = cursor[1..];
        return value;
    }

    internal static void WriteGuid(IBufferWriter<byte> writer, Guid value)
    {
        var destination = writer.GetSpan(GuidSize);
        if (!value.TryWriteBytes(destination))
        {
            throw new LegacyProtocolEncodeException("Failed to encode a 16-byte identifier");
        }

        writer.Advance(GuidSize);
    }

    internal static Guid ReadGuid(ref ReadOnlySpan<byte> cursor)
    {
        Ensure(cursor, GuidSize);
        var value = new Guid(cursor[..GuidSize]);
        cursor = cursor[GuidSize..];
        return value;
    }

    internal static void WriteString(IBufferWriter<byte> writer, string value)
    {
        if (value is null)
        {
            throw new LegacyProtocolEncodeException("String field cannot be null");
        }

        int byteCount;
        try
        {
            byteCount = Utf8.GetByteCount(value);
        }
        catch (EncoderFallbackException exception)
        {
            throw new LegacyProtocolEncodeException(
                "String field contains text that cannot be encoded as UTF-8",
                exception
            );
        }

        WriteU32(writer, (uint)byteCount);
        if (byteCount == 0)
        {
            return;
        }

        var destination = writer.GetSpan(byteCount);
        Utf8.GetBytes(value, destination);
        writer.Advance(byteCount);
    }

    internal static string ReadString(ref ReadOnlySpan<byte> cursor)
    {
        var byteCount = ReadU32(ref cursor);
        if (byteCount > (uint)cursor.Length)
        {
            throw new LegacyProtocolDecodeException(
                "String length "
                    + byteCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " exceeds the "
                    + cursor.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " remaining byte(s)"
            );
        }

        return ReadUtf8(ref cursor, (int)byteCount);
    }

    internal static void WriteFixedString(IBufferWriter<byte> writer, string value, int maximumBytes)
    {
        if (value is null)
        {
            throw new LegacyProtocolEncodeException("Fixed string field cannot be null");
        }

        int byteCount;
        try
        {
            byteCount = Utf8.GetByteCount(value);
        }
        catch (EncoderFallbackException exception)
        {
            throw new LegacyProtocolEncodeException(
                "Fixed string field contains text that cannot be encoded as UTF-8",
                exception
            );
        }

        if (byteCount > maximumBytes)
        {
            throw new LegacyProtocolEncodeException(
                "Fixed string uses "
                    + byteCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " byte(s); the schema maximum is "
                    + maximumBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)
            );
        }

        WriteU16(writer, (ushort)byteCount);
        if (byteCount == 0)
        {
            return;
        }

        var destination = writer.GetSpan(byteCount);
        Utf8.GetBytes(value, destination);
        writer.Advance(byteCount);
    }

    internal static string ReadFixedString(ref ReadOnlySpan<byte> cursor, int maximumBytes)
    {
        var byteCount = ReadU16(ref cursor);
        if (byteCount > maximumBytes)
        {
            throw new LegacyProtocolDecodeException(
                "Fixed string length "
                    + byteCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " exceeds the schema maximum of "
                    + maximumBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)
            );
        }

        if (byteCount > cursor.Length)
        {
            throw new LegacyProtocolDecodeException(
                "Fixed string length "
                    + byteCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " exceeds the "
                    + cursor.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " remaining byte(s)"
            );
        }

        return ReadUtf8(ref cursor, byteCount);
    }

    private static string ReadUtf8(ref ReadOnlySpan<byte> cursor, int byteCount)
    {
        Ensure(cursor, byteCount);
        string value;
        try
        {
            value = Utf8.GetString(cursor[..byteCount]);
        }
        catch (DecoderFallbackException exception)
        {
            throw new LegacyProtocolDecodeException("Text field contains invalid UTF-8", exception);
        }

        cursor = cursor[byteCount..];
        return value;
    }

    private static void Ensure(ReadOnlySpan<byte> cursor, int required)
    {
        if (required < 0 || cursor.Length < required)
        {
            throw new LegacyProtocolDecodeException(
                "Payload is truncated: "
                    + required.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " byte(s) required but only "
                    + cursor.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " remain"
            );
        }
    }
}

/// <summary>The failure the old generated codec threw for malformed bytes.</summary>
internal sealed class LegacyProtocolDecodeException : FormatException
{
    internal LegacyProtocolDecodeException(string message)
        : base(message) { }

    internal LegacyProtocolDecodeException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>The failure the old generated codec threw for an unencodable value.</summary>
internal sealed class LegacyProtocolEncodeException : InvalidOperationException
{
    internal LegacyProtocolEncodeException(string message)
        : base(message) { }

    internal LegacyProtocolEncodeException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>The <c>WireMovementMode</c> enum the old schema generated.</summary>
internal enum LegacyMovementMode : byte
{
    Walk = 0,
    Run = 1,
}

/// <summary>The <c>WireChatChannel</c> enum the old schema generated.</summary>
internal enum LegacyChatChannel : byte
{
    Local = 0,
    Global = 1,
    Party = 2,
    Trade = 3,
    Private = 4,
    System = 5,
}

/// <summary>The old generated <c>Move</c> message (wire id 11).</summary>
internal readonly struct LegacyMove
{
    internal LegacyMove(uint actor, uint sequence, byte heading, LegacyMovementMode mode)
    {
        Actor = actor;
        Sequence = sequence;
        Heading = heading;
        Mode = mode;
    }

    internal uint Actor { get; }

    internal uint Sequence { get; }

    internal byte Heading { get; }

    internal LegacyMovementMode Mode { get; }

    internal void WriteTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        LegacyProtocol.WriteU32(writer, Actor);
        LegacyProtocol.WriteU32(writer, Sequence);
        LegacyProtocol.WriteU8(writer, Heading);
        if (!Enum.IsDefined(Mode))
        {
            throw new LegacyProtocolEncodeException(
                "WireMovementMode value "
                    + ((byte)Mode).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is not declared by the schema"
            );
        }

        LegacyProtocol.WriteU8(writer, (byte)Mode);
    }

    internal static LegacyMove ReadFrom(ReadOnlySpan<byte> payload)
    {
        var cursor = payload;
        var actor = LegacyProtocol.ReadU32(ref cursor);
        var sequence = LegacyProtocol.ReadU32(ref cursor);
        var heading = LegacyProtocol.ReadU8(ref cursor);
        var rawMode = LegacyProtocol.ReadU8(ref cursor);
        if (!Enum.IsDefined((LegacyMovementMode)rawMode))
        {
            throw new LegacyProtocolDecodeException(
                "WireMovementMode value "
                    + rawMode.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is not declared by the schema"
            );
        }

        var mode = (LegacyMovementMode)rawMode;
        if (cursor.Length != 0)
        {
            throw new LegacyProtocolDecodeException(
                "Move payload has "
                    + cursor.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " unconsumed byte(s)"
            );
        }

        return new LegacyMove(actor, sequence, heading, mode);
    }
}

/// <summary>The old generated <c>Chat</c> message (wire id 21).</summary>
internal readonly struct LegacyChat
{
    internal LegacyChat(uint actor, uint sequence, LegacyChatChannel channel, string message, string targetName)
    {
        Actor = actor;
        Sequence = sequence;
        Channel = channel;
        Message = message;
        TargetName = targetName;
    }

    internal uint Actor { get; }

    internal uint Sequence { get; }

    internal LegacyChatChannel Channel { get; }

    internal string Message { get; }

    internal string TargetName { get; }

    internal void WriteTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        LegacyProtocol.WriteU32(writer, Actor);
        LegacyProtocol.WriteU32(writer, Sequence);
        if (!Enum.IsDefined(Channel))
        {
            throw new LegacyProtocolEncodeException(
                "WireChatChannel value "
                    + ((byte)Channel).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is not declared by the schema"
            );
        }

        LegacyProtocol.WriteU8(writer, (byte)Channel);
        LegacyProtocol.WriteFixedString(writer, Message, 256);
        LegacyProtocol.WriteFixedString(writer, TargetName, 64);
    }

    internal static LegacyChat ReadFrom(ReadOnlySpan<byte> payload)
    {
        var cursor = payload;
        var actor = LegacyProtocol.ReadU32(ref cursor);
        var sequence = LegacyProtocol.ReadU32(ref cursor);
        var rawChannel = LegacyProtocol.ReadU8(ref cursor);
        if (!Enum.IsDefined((LegacyChatChannel)rawChannel))
        {
            throw new LegacyProtocolDecodeException(
                "WireChatChannel value "
                    + rawChannel.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is not declared by the schema"
            );
        }

        var channel = (LegacyChatChannel)rawChannel;
        var message = LegacyProtocol.ReadFixedString(ref cursor, 256);
        var targetName = LegacyProtocol.ReadFixedString(ref cursor, 64);
        if (cursor.Length != 0)
        {
            throw new LegacyProtocolDecodeException(
                "Chat payload has "
                    + cursor.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " unconsumed byte(s)"
            );
        }

        return new LegacyChat(actor, sequence, channel, message, targetName);
    }
}

/// <summary>The old generated <c>CharacterSummary</c> struct.</summary>
internal readonly struct LegacyCharacterSummary
{
    internal LegacyCharacterSummary(Guid characterId, string name, Guid classId, ushort level)
    {
        CharacterId = characterId;
        Name = name;
        ClassId = classId;
        Level = level;
    }

    internal Guid CharacterId { get; }

    internal string Name { get; }

    internal Guid ClassId { get; }

    internal ushort Level { get; }

    internal void WriteTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        LegacyProtocol.WriteGuid(writer, CharacterId);
        LegacyProtocol.WriteString(writer, Name);
        LegacyProtocol.WriteGuid(writer, ClassId);
        LegacyProtocol.WriteU16(writer, Level);
    }

    internal static LegacyCharacterSummary ReadFrom(ReadOnlySpan<byte> payload)
    {
        var cursor = payload;
        var value = ReadFromCore(ref cursor);
        if (cursor.Length != 0)
        {
            throw new LegacyProtocolDecodeException(
                "CharacterSummary payload has "
                    + cursor.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " unconsumed byte(s)"
            );
        }

        return value;
    }

    internal static LegacyCharacterSummary ReadFromCore(ref ReadOnlySpan<byte> cursor)
    {
        var characterId = LegacyProtocol.ReadGuid(ref cursor);
        var name = LegacyProtocol.ReadString(ref cursor);
        var classId = LegacyProtocol.ReadGuid(ref cursor);
        var level = LegacyProtocol.ReadU16(ref cursor);
        return new LegacyCharacterSummary(characterId, name, classId, level);
    }
}

/// <summary>The old generated <c>AuthResult</c> message (wire id 4), including its fixed 8-slot list.</summary>
internal readonly struct LegacyAuthResult
{
    internal LegacyAuthResult(Guid accountId, LegacyCharacterSummary[] characters, ushort errorCode)
    {
        AccountId = accountId;
        Characters = characters;
        ErrorCode = errorCode;
    }

    internal Guid AccountId { get; }

    internal LegacyCharacterSummary[] Characters { get; }

    internal ushort ErrorCode { get; }

    internal void WriteTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        LegacyProtocol.WriteGuid(writer, AccountId);
        if (Characters is null)
        {
            throw new LegacyProtocolEncodeException("Array field cannot be null");
        }

        if (Characters.Length != 8)
        {
            throw new LegacyProtocolEncodeException("Array field must contain exactly 8 element(s)");
        }

        for (var index = 0; index < 8; index++)
        {
            Characters[index].WriteTo(writer);
        }

        LegacyProtocol.WriteU16(writer, ErrorCode);
    }

    internal static LegacyAuthResult ReadFrom(ReadOnlySpan<byte> payload)
    {
        var cursor = payload;
        var accountId = LegacyProtocol.ReadGuid(ref cursor);
        var characters = new LegacyCharacterSummary[8];
        for (var index = 0; index < 8; index++)
        {
            characters[index] = LegacyCharacterSummary.ReadFromCore(ref cursor);
        }

        var errorCode = LegacyProtocol.ReadU16(ref cursor);
        if (cursor.Length != 0)
        {
            throw new LegacyProtocolDecodeException(
                "AuthResult payload has "
                    + cursor.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " unconsumed byte(s)"
            );
        }

        return new LegacyAuthResult(accountId, characters, errorCode);
    }
}
