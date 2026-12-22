using System.Collections.Immutable;
using CryBits.CodeGen.Tests.Harness;
using CryBits.Core.Hashing;
using CryBits.Protocol.Schema;
using CryBits.Protocol.Schema.Canonicalization;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Tests;

/// <summary>Asserts the shape, determinism, and hash of the generated protocol source.</summary>
public sealed class ProtocolEmissionTests
{
    [Fact]
    public void GeneratedSource_ContainsStableSurface()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/golden.cbs", TestSchemas.Golden));

        Assert.Empty(run.Diagnostics);
        string source = run.Source;
        Assert.Contains("namespace CryBits.Networking.Messages", source, StringComparison.Ordinal);
        Assert.Contains("namespace CryBits.Networking.Errors", source, StringComparison.Ordinal);
        Assert.Contains("public static class MessageChannels", source, StringComparison.Ordinal);
        Assert.Contains("public static class MessageIds", source, StringComparison.Ordinal);
        Assert.Contains("public const ushort Ping = 5;", source, StringComparison.Ordinal);
        Assert.Contains("public enum Mode : byte", source, StringComparison.Ordinal);
        Assert.Contains("public readonly struct Ping", source, StringComparison.Ordinal);
        Assert.Contains("public uint Sequence { get; }", source, StringComparison.Ordinal);
        Assert.Contains("public string? Label { get; }", source, StringComparison.Ordinal);
        Assert.Contains("public static readonly ContentHash Hash = ContentHash.Parse(\"", source, StringComparison.Ordinal);
        Assert.Contains("public void WriteTo(IBufferWriter<byte> writer)", source, StringComparison.Ordinal);
        Assert.Contains("public static Ping ReadFrom(ReadOnlySpan<byte> payload)", source, StringComparison.Ordinal);
        Assert.Contains("public static class MessageRegistry", source, StringComparison.Ordinal);
        Assert.Contains("public static bool TryWrite(ushort messageId, object message, IBufferWriter<byte> writer)", source, StringComparison.Ordinal);
        Assert.Contains("public static bool TryRead(ushort messageId, ReadOnlySpan<byte> payload, out object? message)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", source, StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedSource_MatchesGolden()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/golden.cbs", TestSchemas.Golden));

        Assert.Equal(ProtocolGoldenSource.Expected, run.Source);
    }

    [Fact]
    public void StructGoldenSource_MatchesGolden()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/golden_struct.cbs", TestSchemas.GoldenStruct));

        Assert.Empty(run.Diagnostics);
        Assert.Equal(ProtocolGoldenSource.StructExpected, run.Source);
        Assert.Contains("public readonly struct Point", run.Source, StringComparison.Ordinal);
        AssertNoDiagnostics(CompiledProtocol.Create(run.Source));
    }

    [Fact]
    public void GeneratedSource_CompilesWithoutDiagnostics()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/golden.cbs", TestSchemas.Golden));
        CompiledProtocol compiled = CompiledProtocol.Create(run.Source);

        AssertNoDiagnostics(compiled);
    }

    [Fact]
    public void GeneratedSource_IsStableAcrossRuns()
    {
        GeneratorRun first = GeneratorHarness.Run(("schemas/golden.cbs", TestSchemas.Golden));
        GeneratorRun second = GeneratorHarness.Run(("schemas/golden.cbs", TestSchemas.Golden));

        Assert.Equal(first.Source, second.Source);
        Assert.Equal(first.Diagnostics.Length, second.Diagnostics.Length);
    }

    [Fact]
    public void GeneratedSource_IsIndependentOfAdditionalFileOrder()
    {
        const string first = """
            message Beta (id = 2, channel = control) {
                1: u16 value;
            }
            """;
        const string second = """
            message Alpha (id = 1, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun forward = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));
        GeneratorRun reversed = GeneratorHarness.Run(("schemas/b.cbs", second), ("schemas/a.cbs", first));

        Assert.Empty(forward.Diagnostics);
        Assert.Equal(forward.Source, reversed.Source);
        Assert.True(forward.Source.IndexOf("Alpha", StringComparison.Ordinal) < forward.Source.IndexOf("Beta", StringComparison.Ordinal));
    }

    [Fact]
    public void NoSchemaFiles_ProducesNoSource()
    {
        GeneratorRun run = GeneratorHarness.Run();

        Assert.Empty(run.Sources);
        Assert.Empty(run.Diagnostics);
    }

    [Fact]
    public void NonSchemaAdditionalFile_IsIgnored()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/readme.txt", "message NotASchema (id = 1)"));

        Assert.Empty(run.Sources);
        Assert.Empty(run.Diagnostics);
    }

    [Fact]
    public void EmptySchema_ProducesHashAndEmptyRegistry()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/empty.cbs", string.Empty));

        Assert.Empty(run.Diagnostics);
        Assert.Contains("public static class MessageIds", run.Source, StringComparison.Ordinal);
        Assert.Contains("public static class MessageRegistry", run.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("public const ushort", run.Source, StringComparison.Ordinal);
        AssertNoDiagnostics(CompiledProtocol.Create(run.Source));
    }

    [Fact]
    public void EnumUnderlyingType_UsesSmallestLosslessWidth()
    {
        const string schema = """
            enum ByteMode {
                Low = 0;
                High = 255;
            }

            enum UShortMode {
                Low = 0;
                High = 256;
            }

            enum IntMode {
                Low = 0;
                High = 70000;
            }

            message Holder (id = 1, channel = control) {
                1: ByteMode a;
                2: UShortMode b;
                3: IntMode c;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/enums.cbs", schema));

        Assert.Empty(run.Diagnostics);
        Assert.Contains("public enum ByteMode : byte", run.Source, StringComparison.Ordinal);
        Assert.Contains("public enum UShortMode : ushort", run.Source, StringComparison.Ordinal);
        Assert.Contains("public enum IntMode : int", run.Source, StringComparison.Ordinal);
        AssertNoDiagnostics(CompiledProtocol.Create(run.Source));
    }

    [Fact]
    public void MessageIds_AreEmittedInAscendingIdOrder()
    {
        const string schema = """
            message Third (id = 30, channel = control) {
                1: u8 value;
            }

            message First (id = 10, channel = control) {
                1: u8 value;
            }

            message Second (id = 20, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/ids.cbs", schema));

        Assert.Empty(run.Diagnostics);
        int first = run.Source.IndexOf("public const ushort First", StringComparison.Ordinal);
        int second = run.Source.IndexOf("public const ushort Second", StringComparison.Ordinal);
        int third = run.Source.IndexOf("public const ushort Third", StringComparison.Ordinal);
        Assert.True(first >= 0 && second >= 0 && third >= 0);
        Assert.True(first < second);
        Assert.True(second < third);
    }

    [Fact]
    public void SchemaHash_EqualsSha256OfCanonicalText()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/hash.cbs", TestSchemas.HashSample));

        Assert.Empty(run.Diagnostics);
        var compiledSchema = SchemaFrontend.Compile(TestSchemas.HashSample);
        Assert.True(compiledSchema.IsValid);
        string canonical = SchemaCanonicalizer.Canonicalize(compiledSchema.Document!);
        ContentHash expected = ContentHash.FromUtf8(canonical);

        Assert.Contains("ContentHash.Parse(\"" + expected.ToHex() + "\")", run.Source, StringComparison.Ordinal);

        CompiledProtocol protocol = CompiledProtocol.Create(run.Source);
        AssertNoDiagnostics(protocol);
        var generated = (ContentHash)protocol.ReadStaticField("CryBits.Networking.Messages.ProtocolSchema", "Hash")!;
        Assert.Equal(expected, generated);
    }

    [Fact]
    public void MultiFileSchemaHash_IsPartitioningIndependent()
    {
        const string first = """
            message Beta (id = 2, channel = control) {
                1: u16 value;
            }
            """;
        const string second = """
            message Alpha (id = 1, channel = control) {
                1: u8 value;
            }
            """;
        const string merged = """
            message Alpha (id = 1, channel = control) {
                1: u8 value;
            }

            message Beta (id = 2, channel = control) {
                1: u16 value;
            }
            """;

        GeneratorRun split = GeneratorHarness.Run(("schemas/b.cbs", second), ("schemas/a.cbs", first));
        GeneratorRun single = GeneratorHarness.Run(("schemas/merged.cbs", merged));

        Assert.Empty(split.Diagnostics);
        Assert.Empty(single.Diagnostics);
        Assert.Equal(single.Source, split.Source);
    }

    [Fact]
    public void CommentAndWhitespaceOnlyEdits_ProduceIdenticalSource()
    {
        const string compact = """
            message Ping (id = 5, channel = bulk) {
                1: u32 sequence = 0;
                2: optional<fixed_string<16>> label;
            }
            """;
        const string commented = """
            // Leading comment.

            /* Block comment around the message. */
            message Ping(id = 5, channel = bulk) {
                // Field comment.
                1: u32 sequence = 0;

                2: optional<fixed_string<16>> label;
            }
            """;

        GeneratorRun first = GeneratorHarness.Run(("schemas/a.cbs", compact));
        GeneratorRun second = GeneratorHarness.Run(("schemas/b.cbs", commented));

        Assert.Empty(first.Diagnostics);
        Assert.Empty(second.Diagnostics);
        Assert.Equal(first.Source, second.Source);
    }

    private static void AssertNoDiagnostics(CompiledProtocol compiled)
    {
        ImmutableArray<Diagnostic> problems = compiled.Diagnostics
            .Where(static diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .ToImmutableArray();

        Assert.True(
            problems.Length == 0,
            "Generated code produced diagnostics: " + string.Join(" | ", problems.Select(static diagnostic => diagnostic.ToString())));
    }
}
