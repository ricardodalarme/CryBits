using CryBits.CodeGen.Tests.Harness;

namespace CryBits.CodeGen.Tests;

/// <summary>Asserts the non-throwing registry contract used by framing and handshake.</summary>
public sealed class ProtocolRegistryTests
{
    private const string Schema = """
        message Sample (id = 1, channel = control) {
            1: u32 value;
        }

        message Other (id = 2, channel = control) {
            1: u8 value;
        }
        """;

    private const string Driver = """
        using System.Buffers;
        using CryBits.Networking.Errors;
        using CryBits.Networking.Messages;

        namespace CryBits.CodeGen.Tests.Generated;

        public static class RegistryDriver
        {
            public static string ReadMalformed(byte[] payload)
            {
                bool ok = MessageRegistry.TryRead(MessageIds.Sample, payload, out object? message, out ProtocolDecodeError error);
                return Summarize(ok, message, error);
            }

            public static string ReadUnknown(byte[] payload)
            {
                bool ok = MessageRegistry.TryRead((ushort)65000, payload, out object? message, out ProtocolDecodeError error);
                return Summarize(ok, message, error);
            }

            public static string ReadKnown(byte[] payload)
            {
                bool ok = MessageRegistry.TryRead(MessageIds.Sample, payload, out object? message, out ProtocolDecodeError error);
                return Summarize(ok, message, error);
            }

            public static bool WriteMismatched()
            {
                var writer = new ArrayBufferWriter<byte>();
                return MessageRegistry.TryWrite(MessageIds.Sample, "not a payload", writer);
            }

            public static bool WriteWrongIdForPayload()
            {
                var writer = new ArrayBufferWriter<byte>();
                return MessageRegistry.TryWrite(MessageIds.Other, new Sample(1u), writer);
            }

            private static string Summarize(bool ok, object? message, ProtocolDecodeError error)
            {
                return (ok ? "ok" : "fail") + "|" + error.Code + "|"
                    + (error.Detail is null ? "no-detail" : "detail") + "|"
                    + (message is Sample sample
                        ? sample.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : "no-message");
            }
        }
        """;

    private static readonly Lazy<CompiledProtocol> LazyProtocol = new Lazy<CompiledProtocol>(
        () => CompiledProtocol.Create(
            GeneratorHarness.Run(("schemas/registry.cbs", Schema)).Source,
            Driver));

    private const string DriverType = "CryBits.CodeGen.Tests.Generated.RegistryDriver";

    private static CompiledProtocol Protocol => LazyProtocol.Value;

    [Fact]
    public void TryRead_KnownMalformedPayload_ReturnsStructuredFailure()
    {
        string result = (string)Protocol.Invoke(DriverType, "ReadMalformed", Array.Empty<byte>())!;

        Assert.Equal("fail|MalformedPayload|detail|no-message", result);
    }

    [Fact]
    public void TryRead_UnknownMessageId_ReturnsUnknownIdFailure()
    {
        string result = (string)Protocol.Invoke(DriverType, "ReadUnknown", new byte[] { 1, 2, 3, 4 })!;

        Assert.Equal("fail|UnknownMessageId|detail|no-message", result);
    }

    [Fact]
    public void TryRead_KnownPayload_ReturnsMessageAndNoError()
    {
        string result = (string)Protocol.Invoke(DriverType, "ReadKnown", new byte[] { 5, 0, 0, 0 })!;

        Assert.Equal("ok|None|no-detail|5", result);
    }

    [Fact]
    public void TryWrite_MismatchedPayloadType_ReturnsFalse()
    {
        Assert.False((bool)Protocol.Invoke(DriverType, "WriteMismatched")!);
    }

    [Fact]
    public void TryWrite_PayloadForDifferentId_ReturnsFalse()
    {
        Assert.False((bool)Protocol.Invoke(DriverType, "WriteWrongIdForPayload")!);
    }
}
