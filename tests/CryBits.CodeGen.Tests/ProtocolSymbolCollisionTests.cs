using CryBits.CodeGen.Tests.Harness;

namespace CryBits.CodeGen.Tests;

/// <summary>
/// Asserts the generator enforces one symbol table across every schema file and the
/// helpers it emits itself.
/// </summary>
public sealed class ProtocolSymbolCollisionTests
{
    [Theory]
    [InlineData("MessageIds")]
    [InlineData("MessageRegistry")]
    [InlineData("MessageChannels")]
    [InlineData("MessageChannel")]
    [InlineData("ProtocolSchema")]
    [InlineData("ProtocolWire")]
    [InlineData("ProtocolDecodeException")]
    [InlineData("ProtocolEncodeException")]
    [InlineData("ProtocolDecodeError")]
    [InlineData("ProtocolDecodeErrorCode")]
    [InlineData("EncoderFallbackException")]
    public void DeclarationNamedAfterGeneratedType_ReportsCBG001(string name)
    {
        GeneratorRun run = GeneratorHarness.Run(
            ("schemas/reserved_type.cbs", "message " + name + " (id = 1, channel = control) {\n  1: u8 value;\n}"));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Theory]
    [InlineData("Equals")]
    [InlineData("Finalize")]
    [InlineData("GetHashCode")]
    [InlineData("GetType")]
    [InlineData("MemberwiseClone")]
    [InlineData("ReferenceEquals")]
    [InlineData("ToString")]
    public void MessageNamedAfterObjectMember_ReportsCBG001(string name)
    {
        GeneratorRun run = GeneratorHarness.Run(
            ("schemas/object_member.cbs", "message " + name + " (id = 1, channel = control) {\n  1: u8 value;\n}"));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Theory]
    [InlineData("ArgumentNullException")]
    [InlineData("BinaryPrimitives")]
    [InlineData("ContentHash")]
    [InlineData("Convert")]
    [InlineData("CultureInfo")]
    [InlineData("DecoderFallbackException")]
    [InlineData("Guid")]
    [InlineData("IBufferWriter")]
    [InlineData("ReadOnlyMemory")]
    [InlineData("ReadOnlySpan")]
    [InlineData("Span")]
    [InlineData("UTF8Encoding")]
    public void DeclarationShadowingFrameworkType_ReportsCBG001(string name)
    {
        GeneratorRun run = GeneratorHarness.Run(
            ("schemas/framework_type.cbs", "message " + name + " (id = 1, channel = control) {\n  1: u8 value;\n}"));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void EnumWireHelperName_IsReserved()
    {
        const string schema = """
            enum Mode {
                Off = 0;
            }

            struct ModeWire {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/wire_collision.cbs", schema));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Contains(
            run.DiagnosticsWithId("CBG001"),
            static diagnostic => diagnostic.GetMessage().Contains("ModeWire", StringComparison.Ordinal));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void CrossKindNameCollisionAcrossFiles_ReportsCBG001()
    {
        const string first = """
            enum Shared {
                A = 1;
            }
            """;
        const string second = """
            message Shared (id = 1, channel = control) {
                1: Shared value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void MessageAndStructNameCollisionAcrossFiles_ReportsCBG001()
    {
        const string first = """
            struct Shared {
                1: u8 value;
            }

            message First (id = 1, channel = control) {
                1: Shared value;
            }
            """;
        const string second = """
            message Shared (id = 2, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void EnumAndStructNameCollisionAcrossFiles_ReportsCBG001()
    {
        const string first = """
            enum Shared {
                A = 1;
            }
            """;
        const string second = """
            struct Shared {
                1: u8 value;
            }

            message Holder (id = 1, channel = control) {
                1: Shared value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void CrossFileMessageNameCollision_ReportsCBG001()
    {
        const string first = """
            message Shared (id = 1, channel = control) {
                1: u8 value;
            }
            """;
        const string second = """
            message Shared (id = 2, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }
}
