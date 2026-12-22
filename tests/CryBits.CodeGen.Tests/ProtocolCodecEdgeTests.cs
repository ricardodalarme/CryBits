using System.Reflection;
using CryBits.CodeGen.Tests.Harness;

namespace CryBits.CodeGen.Tests;

/// <summary>Codec edge cases: enum aliases, checked builds, optionals, and endianness.</summary>
public sealed class ProtocolCodecEdgeTests
{
    [Fact]
    public void DuplicateEnumValues_EmitOneCaseLabelAndRoundTrip()
    {
        const string schema = """
            enum Alias {
                First = 1;
                Second = 1;
                Third = 2;
            }

            message Carrier (id = 1, channel = control) {
                1: Alias value;
            }
            """;
        const string driver = """
            using System.Buffers;
            using CryBits.Networking.Messages;

            namespace CryBits.CodeGen.Tests.Generated;

            public static class AliasDriver
            {
                public static bool IsDefined(int raw) => AliasWire.IsDefined((Alias)raw);

                public static byte[] Encode(int raw)
                {
                    var writer = new ArrayBufferWriter<byte>();
                    new Carrier((Alias)raw).WriteTo(writer);
                    return writer.WrittenSpan.ToArray();
                }

                public static object Decode(byte[] payload) => Carrier.ReadFrom(payload);
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/alias.cbs", schema));
        Assert.Empty(run.Diagnostics);
        Assert.Equal(1, CountOccurrences(run.Source, "case (Alias)1:"));
        Assert.Equal(1, CountOccurrences(run.Source, "case (Alias)2:"));

        CompiledProtocol protocol = CompiledProtocol.Create(run.Source, driver);
        Assert.Empty(protocol.Diagnostics);

        const string driverType = "CryBits.CodeGen.Tests.Generated.AliasDriver";
        Assert.True((bool)protocol.Invoke(driverType, "IsDefined", 1)!);
        Assert.True((bool)protocol.Invoke(driverType, "IsDefined", 2)!);
        Assert.False((bool)protocol.Invoke(driverType, "IsDefined", 3)!);

        Assert.Equal(new byte[] { 0x01 }, (byte[])protocol.Invoke(driverType, "Encode", 1)!);
        Assert.Equal(new byte[] { 0x02 }, (byte[])protocol.Invoke(driverType, "Encode", 2)!);
        object decoded = protocol.Invoke(driverType, "Decode", new byte[] { 0x01 })!;
        Assert.Equal("First", protocol.ReadProperty(decoded, "Value")!.ToString());
    }

    [Fact]
    public void CheckedBuild_SignedBytesRoundTripWithoutOverflow()
    {
        var options = CompiledProtocol.DefaultOptions().WithOverflowChecks(true);
        CompiledProtocol protocol = CompiledProtocol.Create(
            KitchenSink.Run.Source,
            TestSchemas.KitchenSinkDriver,
            options);

        Assert.Empty(protocol.Diagnostics);

        var payload = (byte[])protocol.Invoke(KitchenSink.DriverType, "EncodeEverything")!;
        object decoded = protocol.Invoke(KitchenSink.DriverType, "DecodeEverything", payload)!;

        Assert.Equal((sbyte)-100, protocol.ReadProperty(decoded, "AI8"));
        Assert.Equal((short)-30000, protocol.ReadProperty(decoded, "AI16"));
        Assert.Equal(-2000000000, protocol.ReadProperty(decoded, "AI32"));
        Assert.Equal(-8000000000000000000L, protocol.ReadProperty(decoded, "AI64"));
    }

    [Fact]
    public void OptionalEnumUuidBoolBytesAndFixedString_RoundTrip()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/structs.cbs", TestSchemas.Structs));
        CompiledProtocol protocol = CompiledProtocol.Create(run.Source, TestSchemas.StructDriver);
        const string driver = "CryBits.CodeGen.Tests.Generated.StructDriver";

        var payload = (byte[])protocol.Invoke(driver, "EncodeOptionalShapes")!;
        object decoded = protocol.Invoke(driver, "DecodeOptionalShapes", payload)!;

        Assert.Equal((byte)3, protocol.ReadProperty(decoded, "MaybeByte"));
        Assert.Equal(new Guid("00112233-4455-6677-8899-aabbccddeeff"), protocol.ReadProperty(decoded, "MaybeId"));
        Assert.Equal(true, protocol.ReadProperty(decoded, "MaybeFlag"));
        Assert.Equal(new byte[] { 1, 2 }, ((ReadOnlyMemory<byte>)protocol.ReadProperty(decoded, "MaybeBytes")!).ToArray());
        Assert.Equal("ééé", protocol.ReadProperty(decoded, "MaybeText"));
        Assert.Equal("B", protocol.ReadProperty(decoded, "MaybeEnum")!.ToString());
    }

    [Fact]
    public void OptionalShapes_AllAbsent_RoundTripAsNulls()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/structs.cbs", TestSchemas.Structs));
        CompiledProtocol protocol = CompiledProtocol.Create(run.Source, TestSchemas.StructDriver);
        const string driver = "CryBits.CodeGen.Tests.Generated.StructDriver";

        var payload = (byte[])protocol.Invoke(driver, "EncodeOptionalAbsent")!;
        object decoded = protocol.Invoke(driver, "DecodeOptionalShapes", payload)!;

        Assert.Equal(6, payload.Length);
        Assert.Null(protocol.ReadProperty(decoded, "MaybeByte"));
        Assert.Null(protocol.ReadProperty(decoded, "MaybeId"));
        Assert.Null(protocol.ReadProperty(decoded, "MaybeFlag"));
        Assert.Null(protocol.ReadProperty(decoded, "MaybeBytes"));
        Assert.Null(protocol.ReadProperty(decoded, "MaybeText"));
        Assert.Null(protocol.ReadProperty(decoded, "MaybeEnum"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abcd")]
    [InlineData("éé")]
    public void FixedString_ExactAndEmptyValues_RoundTrip(string value)
    {
        var protocol = KitchenSink.Protocol;
        var payload = (byte[])protocol.Invoke(KitchenSink.DriverType, "EncodeFixedOnly", value)!;
        object decoded = protocol.Invoke(KitchenSink.DriverType, "DecodeFixedOnly", payload)!;

        Assert.Equal(value, protocol.ReadProperty(decoded, "Text"));
    }

    [Fact]
    public void FixedString_MultibyteOverMaximum_IsRejected()
    {
        var protocol = KitchenSink.Protocol;

        Exception? captured = Record.Exception(
            () => protocol.Invoke(KitchenSink.DriverType, "EncodeFixedOnly", "ééé"));

        var invocation = Assert.IsType<TargetInvocationException>(captured);
        var inner = Assert.IsType<TargetInvocationException>(invocation).InnerException!;
        Assert.Equal("CryBits.Networking.Errors.ProtocolEncodeException", inner.GetType().FullName);
    }

    [Theory]
    [InlineData("EncodeText")]
    [InlineData("EncodeFixed")]
    public void LoneSurrogate_IsWrappedAsProtocolEncodeException(string method)
    {
        const string schema = """
            message Text (id = 1, channel = control) {
                1: string value;
            }

            message Fixed (id = 2, channel = control) {
                1: fixed_string<8> value;
            }
            """;
        const string driver = """
            using System.Buffers;
            using CryBits.Networking.Messages;

            namespace CryBits.CodeGen.Tests.Generated;

            public static class SurrogateDriver
            {
                public static byte[] EncodeText(string value)
                {
                    var writer = new ArrayBufferWriter<byte>();
                    new Text(value).WriteTo(writer);
                    return writer.WrittenSpan.ToArray();
                }

                public static byte[] EncodeFixed(string value)
                {
                    var writer = new ArrayBufferWriter<byte>();
                    new Fixed(value).WriteTo(writer);
                    return writer.WrittenSpan.ToArray();
                }
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/surrogate.cbs", schema));
        Assert.Empty(run.Diagnostics);
        CompiledProtocol protocol = CompiledProtocol.Create(run.Source, driver);

        Exception? captured = Record.Exception(
            () => protocol.Invoke("CryBits.CodeGen.Tests.Generated.SurrogateDriver", method, "\uD800"));

        var invocation = Assert.IsType<TargetInvocationException>(captured);
        var encode = invocation.InnerException!;
        Assert.Equal("CryBits.Networking.Errors.ProtocolEncodeException", encode.GetType().FullName);
        Assert.Contains("UTF-8", encode.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Endianness_AllSignedAndUnsignedWidths_AreLittleEndian()
    {
        const string schema = """
            message Endian (id = 1, channel = control) {
                1: u32 a;
                2: u64 b;
                3: i16 c;
                4: i64 d;
                5: i8 e;
            }
            """;
        const string driver = """
            using System.Buffers;
            using CryBits.Networking.Messages;

            namespace CryBits.CodeGen.Tests.Generated;

            public static class EndianDriver
            {
                public static byte[] Encode()
                {
                    var writer = new ArrayBufferWriter<byte>();
                    new Endian(0x01020304u, 0x0102030405060708ul, -2, -2L, -2).WriteTo(writer);
                    return writer.WrittenSpan.ToArray();
                }
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/endian.cbs", schema));
        Assert.Empty(run.Diagnostics);
        CompiledProtocol protocol = CompiledProtocol.Create(run.Source, driver);

        var payload = (byte[])protocol.Invoke("CryBits.CodeGen.Tests.Generated.EndianDriver", "Encode")!;

        Assert.Equal(
            new byte[]
            {
                0x04, 0x03, 0x02, 0x01,
                0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01,
                0xFE, 0xFF,
                0xFE, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
                0xFE,
            },
            payload);
    }

    [Fact]
    public void ArraysOfStringsFixedStringsAndEnums_RoundTrip()
    {
        const string schema = """
            enum Small {
                A = 0;
                B = 1;
            }

            message Arrays (id = 1, channel = control) {
                1: array<string, 2> names;
                2: array<fixed_string<4>, 2> tags;
                3: array<Small, 2> modes;
            }
            """;
        const string driver = """
            using System.Buffers;
            using CryBits.Networking.Messages;

            namespace CryBits.CodeGen.Tests.Generated;

            public static class ArraysDriver
            {
                public static byte[] Encode()
                {
                    var writer = new ArrayBufferWriter<byte>();
                    new Arrays(
                        new[] { "alpha", "" },
                        new[] { "ab", "éé" },
                        new[] { Small.A, Small.B }).WriteTo(writer);
                    return writer.WrittenSpan.ToArray();
                }

                public static object Decode(byte[] payload) => Arrays.ReadFrom(payload);
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/arrays.cbs", schema));
        Assert.Empty(run.Diagnostics);
        CompiledProtocol protocol = CompiledProtocol.Create(run.Source, driver);

        var payload = (byte[])protocol.Invoke("CryBits.CodeGen.Tests.Generated.ArraysDriver", "Encode")!;
        object decoded = protocol.Invoke("CryBits.CodeGen.Tests.Generated.ArraysDriver", "Decode", payload)!;

        Assert.Equal(new[] { "alpha", "" }, (string[])protocol.ReadProperty(decoded, "Names")!);
        Assert.Equal(new[] { "ab", "éé" }, (string[])protocol.ReadProperty(decoded, "Tags")!);
        var modes = (Array)protocol.ReadProperty(decoded, "Modes")!;
        Assert.Equal("A", modes.GetValue(0)!.ToString());
        Assert.Equal("B", modes.GetValue(1)!.ToString());
    }

    [Fact]
    public void GeneratedSource_CompilesWithWarningsAsErrors()
    {
        var options = CompiledProtocol.DefaultOptions()
            .WithGeneralDiagnosticOption(Microsoft.CodeAnalysis.ReportDiagnostic.Error);

        CompiledProtocol protocol = CompiledProtocol.Create(KitchenSink.Run.Source, TestSchemas.KitchenSinkDriver, options);

        Assert.Empty(protocol.Diagnostics);
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
