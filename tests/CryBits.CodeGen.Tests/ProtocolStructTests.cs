using System.Collections.Immutable;
using System.Reflection;
using CryBits.CodeGen.Tests.Harness;
using CryBits.Core.Hashing;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Tests;

/// <summary>Round-trips generated struct payloads, including nesting and arrays.</summary>
public sealed class ProtocolStructTests
{
    private const string Driver = "CryBits.CodeGen.Tests.Generated.StructDriver";

    private static readonly Lazy<GeneratorRun> LazyRun = new Lazy<GeneratorRun>(
        () => GeneratorHarness.Run(("schemas/structs.cbs", TestSchemas.Structs)));

    private static readonly Lazy<CompiledProtocol> LazyProtocol = new Lazy<CompiledProtocol>(
        () => CompiledProtocol.Create(Run.Source, TestSchemas.StructDriver));

    private static GeneratorRun Run => LazyRun.Value;

    private static CompiledProtocol Protocol => LazyProtocol.Value;

    [Fact]
    public void StructSchema_IsCleanAndCompiles()
    {
        Assert.Empty(Run.Diagnostics);
        Assert.Empty(Problems());
        Assert.Contains("public readonly struct Point", Run.Source, StringComparison.Ordinal);
        Assert.Contains("public readonly struct Bag", Run.Source, StringComparison.Ordinal);
        Assert.Contains("internal static Outer ReadFromCore(ref ReadOnlySpan<byte> cursor)", Run.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void Struct_StandaloneRoundTrip()
    {
        var payload = (byte[])Protocol.Invoke(Driver, "EncodePoint", -5, 900)!;
        object decoded = Protocol.Invoke(Driver, "DecodePoint", payload)!;

        Assert.Equal(-5, Protocol.ReadProperty(decoded, "X"));
        Assert.Equal(900, Protocol.ReadProperty(decoded, "Y"));
    }

    [Fact]
    public void Struct_StandaloneReadRejectsTrailingBytes()
    {
        var payload = new byte[] { 1, 0, 0, 0, 2, 0, 0, 0, 0 };

        Exception? captured = Record.Exception(() => Protocol.Invoke(Driver, "DecodePoint", payload));
        var invocation = Assert.IsType<TargetInvocationException>(captured);
        Assert.Equal("CryBits.Networking.Errors.ProtocolDecodeException", invocation.InnerException!.GetType().FullName);
    }

    [Fact]
    public void Struct_NestedAndHash32RoundTrip()
    {
        var payload = (byte[])Protocol.Invoke(Driver, "EncodeHolder")!;
        object decoded = Protocol.Invoke(Driver, "DecodeHolder", payload)!;

        object outer = Protocol.ReadProperty(decoded, "Outer")!;
        Assert.Equal((ushort)7, Protocol.ReadProperty(outer, "Version"));

        object inner = Protocol.ReadProperty(outer, "Inner")!;
        Assert.Equal("inner label", Protocol.ReadProperty(inner, "Label"));
        Assert.Equal(ContentHash.FromUtf8("inner"), Protocol.ReadProperty(inner, "Id"));

        Assert.Equal(ContentHash.FromUtf8("digest"), Protocol.ReadProperty(decoded, "Digest"));

        var points = (Array)Protocol.ReadProperty(decoded, "Points")!;
        Assert.Equal(2, points.Length);
        Assert.Equal(3, Protocol.ReadProperty(points.GetValue(1)!, "X"));
        Assert.Equal(4, Protocol.ReadProperty(points.GetValue(1)!, "Y"));

        object maybePoint = Protocol.ReadProperty(decoded, "MaybePoint")!;
        Assert.Equal(5, Protocol.ReadProperty(maybePoint, "X"));
    }

    [Fact]
    public void Struct_ArrayOptionalBytesAndFixedStringRoundTrip()
    {
        var payload = (byte[])Protocol.Invoke(Driver, "EncodeBag", true)!;
        object decoded = Protocol.Invoke(Driver, "DecodeBag", payload)!;

        var points = (Array)Protocol.ReadProperty(decoded, "Points")!;
        Assert.Equal(3, points.Length);
        Assert.Equal(3, Protocol.ReadProperty(points.GetValue(2)!, "X"));

        object maybePoint = Protocol.ReadProperty(decoded, "MaybePoint")!;
        Assert.Equal(8, Protocol.ReadProperty(maybePoint, "Y"));

        Assert.Equal(new byte[] { 9, 8 }, ((ReadOnlyMemory<byte>)Protocol.ReadProperty(decoded, "Payload")!).ToArray());
        Assert.Equal("tag", Protocol.ReadProperty(decoded, "Tag"));

        object maybeInner = Protocol.ReadProperty(decoded, "MaybeInner")!;
        Assert.Equal("opt", Protocol.ReadProperty(maybeInner, "Label"));
    }

    [Fact]
    public void Struct_OptionalStructPresenceByteIsZeroWhenAbsent()
    {
        var payload = (byte[])Protocol.Invoke(Driver, "EncodeBag", false)!;
        object decoded = Protocol.Invoke(Driver, "DecodeBag", payload)!;

        Assert.Null(Protocol.ReadProperty(decoded, "MaybePoint"));
    }

    [Fact]
    public void Struct_SchemaPartitioning_DoesNotChangeGeneratedSource()
    {
        const string inline = """
            struct Point {
                1: i32 x;
                2: i32 y;
            }

            message Holder (id = 1, channel = control) {
                1: Point point;
            }
            """;
        const string pointFile = """
            struct Point {
                1: i32 x;
                2: i32 y;
            }
            """;
        const string holderFile = """
            message Holder (id = 1, channel = control) {
                1: Point point;
            }
            """;

        GeneratorRun single = GeneratorHarness.Run(("schemas/single.cbs", inline));
        GeneratorRun split = GeneratorHarness.Run(("schemas/point.cbs", pointFile), ("schemas/holder.cbs", holderFile));

        Assert.Empty(single.Diagnostics);
        Assert.Empty(split.Diagnostics);
        Assert.Equal(single.Source, split.Source);
    }

    [Fact]
    public void Struct_NameCollisionWithMessage_IsRejected()
    {
        const string schema = """
            struct Shared {
                1: u8 value;
            }

            message Shared (id = 1, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/collision.cbs", schema));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    private static ImmutableArray<Diagnostic> Problems()
    {
        return Protocol.Diagnostics
            .Where(static diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .ToImmutableArray();
    }
}
