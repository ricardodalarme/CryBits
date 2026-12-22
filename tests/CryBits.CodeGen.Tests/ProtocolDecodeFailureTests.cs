using System.Reflection;
using CryBits.CodeGen.Tests.Harness;

namespace CryBits.CodeGen.Tests;

/// <summary>Asserts the generated readers reject malformed payloads with a structured error.</summary>
public sealed class ProtocolDecodeFailureTests
{
    private const string Driver = KitchenSink.DriverType;

    [Fact]
    public void Decode_EveryTruncatedPrefix_Throws()
    {
        var protocol = KitchenSink.Protocol;
        var payload = (byte[])protocol.Invoke(Driver, "EncodeEverything")!;

        Assert.True(payload.Length > 0);
        for (int length = 0; length < payload.Length; length++)
        {
            byte[] truncated = payload.AsSpan(0, length).ToArray();
            AssertDecodeFailure(() => protocol.Invoke(Driver, "DecodeEverything", truncated));
        }
    }

    [Fact]
    public void Decode_TrailingBytes_Throws()
    {
        var protocol = KitchenSink.Protocol;
        var payload = (byte[])protocol.Invoke(Driver, "EncodeNumbers", (ushort)1, 2)!;
        byte[] withTrailing = payload.Concat(new byte[] { 0x00 }).ToArray();

        AssertDecodeFailure(() => protocol.Invoke(Driver, "DecodeNumbers", withTrailing));
    }

    [Fact]
    public void Decode_FixedStringOverSchemaMaximum_Throws()
    {
        var protocol = KitchenSink.Protocol;
        byte[] payload = { 0x05, 0x00, (byte)'a', (byte)'b', (byte)'c', (byte)'d', (byte)'e' };

        AssertDecodeFailure(() => protocol.Invoke(Driver, "DecodeFixedOnly", payload));
    }

    [Fact]
    public void Decode_InvalidUtf8_Throws()
    {
        var protocol = KitchenSink.Protocol;
        byte[] payload = { 0x02, 0x00, 0x00, 0x00, 0xC3, 0x28 };

        AssertDecodeFailure(() => protocol.Invoke(Driver, "DecodeTextOnly", payload));
    }

    [Fact]
    public void Decode_UndefinedEnumValue_Throws()
    {
        var protocol = KitchenSink.Protocol;

        AssertDecodeFailure(() => protocol.Invoke(Driver, "DecodeEnumOnly", new byte[] { 0x03 }));
    }

    [Fact]
    public void Decode_InvalidOptionalPresenceByte_Throws()
    {
        var protocol = KitchenSink.Protocol;

        AssertDecodeFailure(() => protocol.Invoke(Driver, "DecodeOptionalOnly", new byte[] { 0x02, 0x00, 0x00, 0x00, 0x00 }));
    }

    [Fact]
    public void Decode_InvalidBooleanByte_ThrowsWhenBoolIsTheMessage()
    {
        GeneratorRun run = GeneratorHarness.Run((
            "schemas/bool_only.cbs",
            """
            message BoolOnly (id = 1, channel = control) {
                1: bool value;
            }
            """));
        Assert.Empty(run.Diagnostics);

        CompiledProtocol protocol = CompiledProtocol.Create(
            run.Source,
            """
            using CryBits.Networking.Messages;

            namespace CryBits.CodeGen.Tests.Generated;

            public static class BoolOnlyDriver
            {
                public static object Decode(byte[] payload) => BoolOnly.ReadFrom(payload);
            }
            """);

        AssertDecodeFailure(() => protocol.Invoke("CryBits.CodeGen.Tests.Generated.BoolOnlyDriver", "Decode", new byte[] { 0x02 }));
    }

    private static void AssertDecodeFailure(Action action)
    {
        Exception? captured = Record.Exception(action);
        var invocation = Assert.IsType<TargetInvocationException>(captured);
        Exception inner = Assert.IsType<TargetInvocationException>(invocation).InnerException!;
        Assert.Equal("CryBits.Networking.Errors.ProtocolDecodeException", inner.GetType().FullName);
        Assert.IsAssignableFrom<FormatException>(inner);
    }
}
