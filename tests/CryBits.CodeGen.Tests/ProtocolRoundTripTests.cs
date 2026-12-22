using System.Buffers;
using System.Reflection;
using CryBits.CodeGen.Tests.Harness;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Tests;

/// <summary>Round-trips every supported wire shape through the generated codecs.</summary>
public sealed class ProtocolRoundTripTests
{
    private const string Driver = KitchenSink.DriverType;

    [Fact]
    public void KitchenSinkSchema_IsCleanAndCompiles()
    {
        Assert.Empty(KitchenSink.Run.Diagnostics);

        var problems = KitchenSink.Protocol.Diagnostics
            .Where(static diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .ToArray();
        Assert.True(problems.Length == 0, string.Join(" | ", problems.Select(static problem => problem.ToString())));
    }

    [Fact]
    public void MessageIds_ExposeDeclaredValues()
    {
        var compiled = KitchenSink.Protocol;

        Assert.Equal((ushort)1, compiled.ReadStaticField("CryBits.Networking.Messages.MessageIds", "Everything"));
        Assert.Equal((ushort)8, compiled.ReadStaticField("CryBits.Networking.Messages.MessageIds", "ArrayOnly"));
    }

    [Fact]
    public void RoundTrip_PreservesEveryFieldShape()
    {
        var protocol = KitchenSink.Protocol;
        var payload = (byte[])protocol.Invoke(Driver, "EncodeEverything")!;
        object decoded = protocol.Invoke(Driver, "DecodeEverything", payload)!;

        Assert.Equal((byte)200, Read<byte>(decoded, "AU8"));
        Assert.Equal((ushort)60000, Read<ushort>(decoded, "AU16"));
        Assert.Equal(4000000000u, Read<uint>(decoded, "AU32"));
        Assert.Equal(18000000000000000000ul, Read<ulong>(decoded, "AU64"));
        Assert.Equal((sbyte)-100, Read<sbyte>(decoded, "AI8"));
        Assert.Equal((short)-30000, Read<short>(decoded, "AI16"));
        Assert.Equal(-2000000000, Read<int>(decoded, "AI32"));
        Assert.Equal(-8000000000000000000L, Read<long>(decoded, "AI64"));
        Assert.True(Read<bool>(decoded, "ABool"));
        Assert.Equal("hello \u00e9\u00e8", Read<string>(decoded, "AString"));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, Read<ReadOnlyMemory<byte>>(decoded, "ABytes").ToArray());
        Assert.Equal(new Guid("00112233-4455-6677-8899-aabbccddeeff"), Read<Guid>(decoded, "AGuid"));
        Assert.Equal(new Guid("ffeeddcc-bbaa-9988-7766-554433221100"), Read<Guid>(decoded, "AnAsset"));
        Assert.Equal(new Guid("01020304-0506-0708-090a-0b0c0d0e0f10"), Read<Guid>(decoded, "AContent"));
        Assert.Equal("fixed text", Read<string>(decoded, "AFixed"));
        Assert.Equal(12345u, Read<uint>(decoded, "AnOptional"));
        Assert.Equal("present", Read<string>(decoded, "AnOptionalString"));
        Assert.Null(protocol.ReadProperty(decoded, "AnAbsentString"));
        Assert.Equal(new ushort[] { 1, 2, 3 }, Read<ushort[]>(decoded, "AnArray"));
        Assert.Equal(new ulong?[] { 7ul, null }, Read<ulong?[]>(decoded, "AnOptionalArray"));
        Assert.Equal("Two", protocol.ReadProperty(decoded, "ASmall")!.ToString());
        Assert.Equal("Second", protocol.ReadProperty(decoded, "AWide")!.ToString());
        Assert.Equal("High", protocol.ReadProperty(decoded, "AnInt")!.ToString());
        Assert.Equal(
            new[]
            {
                new Guid("11111111-1111-1111-1111-111111111111"),
                new Guid("22222222-2222-2222-2222-222222222222"),
            },
            Read<Guid[]>(decoded, "ANested"));
    }

    [Fact]
    public void Registry_RoundTripsBoxedPayloads()
    {
        var protocol = KitchenSink.Protocol;
        object created = protocol.Invoke(Driver, "CreateEverything")!;
        var direct = (byte[])protocol.Invoke(Driver, "EncodeEverything")!;
        var viaRegistry = (byte[])protocol.Invoke(Driver, "EncodeEverythingRegistry", created)!;

        Assert.Equal(direct, viaRegistry);

        object decoded = protocol.Invoke(Driver, "DecodeEverythingRegistry", viaRegistry)!;
        Assert.Equal((ushort)60000, Read<ushort>(decoded, "AU16"));
        Assert.Equal("Second", protocol.ReadProperty(decoded, "AWide")!.ToString());
    }

    [Fact]
    public void Registry_RejectsUnknownMessageId()
    {
        var protocol = KitchenSink.Protocol;
        var rejected = (bool)protocol.Invoke(Driver, "RegistryRejectsUnknownId", new byte[] { 1, 2, 3 })!;

        Assert.False(rejected);
    }

    [Fact]
    public void Encode_UsesLittleEndianIntegers()
    {
        var protocol = KitchenSink.Protocol;
        var encoded = (byte[])protocol.Invoke(Driver, "EncodeNumbers", (ushort)0x1234, -2)!;

        Assert.Equal(new byte[] { 0x34, 0x12, 0xFE, 0xFF, 0xFF, 0xFF }, encoded);
    }

    [Fact]
    public void Encode_UsesDotNetGuidLayout()
    {
        var protocol = KitchenSink.Protocol;
        var id = new Guid("00112233-4455-6677-8899-aabbccddeeff");
        var encoded = (byte[])protocol.Invoke(Driver, "EncodeGuid", id)!;

        Assert.Equal(id.ToByteArray(), encoded);
    }

    [Fact]
    public void Encode_OptionalWritesOnePresenceByte()
    {
        var protocol = KitchenSink.Protocol;

        Assert.Equal(new byte[] { 0x00 }, (byte[])protocol.Invoke(Driver, "EncodeOptionalOnly", (object?)null)!);
        Assert.Equal(new byte[] { 0x01, 0x39, 0x30, 0x00, 0x00 }, (byte[])protocol.Invoke(Driver, "EncodeOptionalOnly", (uint?)12345)!);
    }

    [Fact]
    public void EmptyPayloadMessage_RoundTripsAndRejectsTrailingBytes()
    {
        GeneratorRun run = GeneratorHarness.Run((
            "schemas/heartbeat.cbs",
            """
            message Heartbeat (id = 3, channel = control) {
            }
            """));
        Assert.Empty(run.Diagnostics);

        CompiledProtocol protocol = CompiledProtocol.Create(
            run.Source,
            """
            using CryBits.Networking.Messages;

            namespace CryBits.CodeGen.Tests.Generated;

            public static class HeartbeatDriver
            {
                public static byte[] Encode()
                {
                    var writer = new System.Buffers.ArrayBufferWriter<byte>();
                    default(Heartbeat).WriteTo(writer);
                    return writer.WrittenSpan.ToArray();
                }

                public static object Decode(byte[] payload) => Heartbeat.ReadFrom(payload);
            }
            """);

        const string driver = "CryBits.CodeGen.Tests.Generated.HeartbeatDriver";
        Assert.Equal(Array.Empty<byte>(), (byte[])protocol.Invoke(driver, "Encode")!);
        Assert.NotNull(protocol.Invoke(driver, "Decode", Array.Empty<byte>()));

        Exception? captured = Record.Exception(() => protocol.Invoke(driver, "Decode", new byte[] { 0x00 }));
        var invocation = Assert.IsType<TargetInvocationException>(captured);
        Assert.Equal("CryBits.Networking.Errors.ProtocolDecodeException", invocation.InnerException!.GetType().FullName);
    }

    [Fact]
    public void Encode_RejectsArrayWithWrongLength()
    {
        var protocol = KitchenSink.Protocol;

        AssertEncodeFailure(() => protocol.Invoke(Driver, "EncodeArrayOnly", new byte[] { 1, 2 }));
    }

    [Fact]
    public void Encode_RejectsUndefinedEnumValue()
    {
        var protocol = KitchenSink.Protocol;

        AssertEncodeFailure(() => protocol.Invoke(Driver, "EncodeEnumOnly", 5));
    }

    [Fact]
    public void Encode_RejectsFixedStringOverSchemaMaximum()
    {
        var protocol = KitchenSink.Protocol;

        AssertEncodeFailure(() => protocol.Invoke(Driver, "EncodeFixedOnly", "abcde"));
    }

    private static T Read<T>(object payload, string propertyName)
    {
        return (T)KitchenSink.Protocol.ReadProperty(payload, propertyName)!;
    }

    private static void AssertEncodeFailure(Action action)
    {
        Exception? captured = Record.Exception(action);
        var invocation = Assert.IsType<TargetInvocationException>(captured);
        Exception inner = Assert.IsType<TargetInvocationException>(invocation).InnerException!;
        Assert.Equal("CryBits.Networking.Errors.ProtocolEncodeException", inner.GetType().FullName);
    }
}
