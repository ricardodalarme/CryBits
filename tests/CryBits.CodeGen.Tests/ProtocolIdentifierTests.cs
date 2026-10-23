using CryBits.CodeGen.Tests.Harness;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Tests;

/// <summary>
/// Asserts schema names cannot produce invalid C# or collide with generated members.
/// </summary>
public sealed class ProtocolIdentifierTests
{
    [Theory]
    [InlineData("class")]
    [InlineData("namespace")]
    [InlineData("internal")]
    [InlineData("readonly")]
    [InlineData("void")]
    [InlineData("object")]
    [InlineData("this")]
    [InlineData("base")]
    [InlineData("public")]
    public void CSharpKeywordDeclarationName_ReportsCBG001(string name)
    {
        GeneratorRun run = GeneratorHarness.Run(
            ("schemas/keyword.cbs", "enum " + name + " {\n  A = 1;\n}"));

        var diagnostics = run.DiagnosticsWithId("CBG001");
        Assert.NotEmpty(diagnostics);
        Assert.All(diagnostics, static diagnostic => Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
        Assert.Empty(run.Sources);
        Assert.EndsWith("keyword.cbs", diagnostics[0].Location.GetLineSpan().Path, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("write_to", "WriteTo")]
    [InlineData("read_from", "ReadFrom")]
    [InlineData("read_from_core", "ReadFromCore")]
    [InlineData("equals", "Equals")]
    [InlineData("get_hash_code", "GetHashCode")]
    [InlineData("get_type", "GetType")]
    [InlineData("to_string", "ToString")]
    [InlineData("memberwise_clone", "MemberwiseClone")]
    [InlineData("finalize", "Finalize")]
    [InlineData("reference_equals", "ReferenceEquals")]
    [InlineData("protocol_wire", "ProtocolWire")]
    public void ReservedGeneratedMemberName_ReportsCBG001(string fieldName, string reservedName)
    {
        const string template = """
            message Holder (id = 1, channel = control) {
                1: u8 FIELD;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(
            ("schemas/reserved.cbs", template.Replace("FIELD", fieldName, StringComparison.Ordinal)));

        var diagnostics = run.DiagnosticsWithId("CBG001");
        Assert.NotEmpty(diagnostics);
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().Contains(reservedName, StringComparison.Ordinal));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void PascalCaseDuplicateFieldNames_ReportCBG001()
    {
        const string schema = """
            message Holder (id = 1, channel = control) {
                1: u8 a_b;
                2: u8 a__b;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/duplicate_member.cbs", schema));

        Assert.NotEmpty(run.DiagnosticsWithId("CBG001"));
        Assert.Contains(
            run.DiagnosticsWithId("CBG001"),
            static diagnostic => diagnostic.GetMessage().Contains("duplicate member name", StringComparison.Ordinal));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void ValidNames_StillGenerate()
    {
        const string schema = """
            message Holder (id = 1, channel = control) {
                1: u8 normal_field;
                2: u8 write_to_value;
            }
            """;

        GeneratorRun run = GeneratorHarness.Run(("schemas/valid.cbs", schema));

        Assert.Empty(run.Diagnostics);
        Assert.Contains("public byte WriteToValue { get; }", run.Source, StringComparison.Ordinal);
    }
}
