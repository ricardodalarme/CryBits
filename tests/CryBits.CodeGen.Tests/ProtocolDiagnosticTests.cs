using CryBits.CodeGen.Tests.Harness;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Tests;

/// <summary>Asserts the stable <c>CBG</c> diagnostic contract of the wire generator.</summary>
public sealed class ProtocolDiagnosticTests
{
    [Fact]
    public void InvalidSchema_ReportsCBG001AndEmitsNothing()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/broken.cbs", "message Broken (id = 1) { 1: u32 }"));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
        Assert.All(run.DiagnosticsWithId("CBG001"), static diagnostic => Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
    }

    [Fact]
    public void MissingMessageId_ReportsCBG001AndEmitsNothing()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/missing_id.cbs", "message NoId (channel = control) { 1: u8 value; }"));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void DuplicateMessageIdAcrossFiles_ReportsCBG002AndEmitsNothing()
    {
        const string first = """
            message First (id = 7, channel = control) {
                1: u8 value;
            }
            """;
        const string second = """
            message Second (id = 7, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        var duplicates = run.DiagnosticsWithId("CBG002");
        Assert.Single(duplicates);
        Assert.Equal(DiagnosticSeverity.Error, duplicates[0].Severity);
        Assert.Contains("7", duplicates[0].GetMessage(), StringComparison.Ordinal);
        Assert.Empty(run.Sources);
    }

    [Theory]
    [InlineData("message", "command")]
    [InlineData("command", "message")]
    [InlineData("command", "command")]
    [InlineData("event", "event")]
    [InlineData("command", "event")]
    [InlineData("event", "command")]
    [InlineData("message", "event")]
    public void NonMessageWireIdCollision_ReportsCBG001AndEmitsNothing(string firstKind, string secondKind)
    {
        GeneratorRun run = GeneratorHarness.Run(
            ("schemas/a.cbs", Declaration(firstKind, "First", 7)),
            ("schemas/b.cbs", Declaration(secondKind, "Second", 7)));

        var errors = run.DiagnosticsWithId("CBG001");
        Assert.NotEmpty(errors);
        Assert.All(errors, static diagnostic => Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
        Assert.Empty(run.DiagnosticsWithId("CBG002"));
        Assert.Empty(run.Sources);
        Assert.Contains(
            errors,
            static diagnostic => diagnostic.Location.GetLineSpan().Path.EndsWith("b.cbs", StringComparison.Ordinal));
    }

    [Fact]
    public void MessageMessageWireIdCollision_ReportsOnlyCBG002()
    {
        GeneratorRun run = GeneratorHarness.Run(
            ("schemas/a.cbs", Declaration("message", "First", 7)),
            ("schemas/b.cbs", Declaration("message", "Second", 7)));

        Assert.Single(run.DiagnosticsWithId("CBG002"));
        Assert.Empty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    private static string Declaration(string kind, string name, int id)
    {
        string header = kind == "message"
            ? "message " + name + " (id = " + id + ", channel = control)"
            : kind + " " + name + " (id = " + id + ")";
        return header + " {\n  1: u8 value;\n}";
    }

    [Fact]
    public void DuplicateMessageNameAcrossFiles_ReportsCBG001AndEmitsNothing()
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

    [Fact]
    public void DuplicateEnumNameAcrossFiles_ReportsCBG001AndEmitsNothing()
    {
        const string first = """
            enum Shared {
                A = 0;
            }

            message First (id = 1, channel = control) {
                1: Shared value;
            }
            """;
        const string second = """
            enum Shared {
                B = 1;
            }

            message Second (id = 2, channel = control) {
                1: Shared value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void ComponentDeclaration_ReportsCBG100AndStillEmitsMessages()
    {
        const string schema = """
            component Transform (id = 1, flags = replicated) {
                1: i32 x;
            }

            message Ping (id = 1, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/component.cbs", schema));

        var info = run.DiagnosticsWithId("CBG100");
        Assert.Single(info);
        Assert.Equal(DiagnosticSeverity.Info, info[0].Severity);
        Assert.Contains("Transform", info[0].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("public readonly struct Ping", run.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void CommandAndEventDeclarations_ReportCBG100Each()
    {
        const string schema = """
            command Move (id = 10) {
                1: u8 direction;
            }

            event Moved (id = 11) {
                1: u64 stamp;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/commands.cbs", schema));

        Assert.Equal(2, run.DiagnosticsWithId("CBG100").Length);
        Assert.All(run.DiagnosticsWithId("CBG100"), static diagnostic => Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity));
        Assert.Contains("public static class MessageRegistry", run.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("public readonly struct Move", run.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("public readonly struct Moved", run.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateMessageIdAcrossFiles_ReportsOnlyCBG002()
    {
        const string first = """
            message First (id = 7, channel = control) {
                1: u8 value;
            }
            """;
        const string second = """
            message Second (id = 7, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        Assert.Single(run.DiagnosticsWithId("CBG002"));
        Assert.Empty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void MismatchedPackages_ReportCBG001()
    {
        const string first = """
            package crybits.one;

            message First (id = 1, channel = control) {
                1: u8 value;
            }
            """;
        const string second = """
            package crybits.two;

            message Second (id = 2, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void SamePackageAcrossFiles_IsAccepted()
    {
        const string first = """
            package crybits.one;

            message First (id = 1, channel = control) {
                1: u8 value;
            }
            """;
        const string second = """
            package crybits.one;

            message Second (id = 2, channel = control) {
                1: u8 value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/a.cbs", first), ("schemas/b.cbs", second));

        Assert.Empty(run.Diagnostics);
        Assert.Contains("public const ushort First", run.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void Diagnostics_AreAttachedToTheSchemaFile()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/broken.cbs", "message Broken (id = 1) { 1: u32 }"));

        Diagnostic diagnostic = run.DiagnosticsWithId("CBG001")[0];
        Assert.EndsWith("broken.cbs", diagnostic.Location.GetLineSpan().Path, StringComparison.Ordinal);
        Assert.True(diagnostic.Location.GetLineSpan().StartLinePosition.Line >= 0);
    }
}
