using CryBits.Protocol.Schema;
using CryBits.Protocol.Schema.Canonicalization;
using CryBits.Protocol.Schema.Model;

namespace CryBits.Networking.Tests.Schema;

/// <summary>Tests for the parse-and-validate frontend gate.</summary>
public sealed class SchemaFrontendTests
{
    [Fact]
    public void Compile_ValidSchema_ReturnsDocument()
    {
        var result = SchemaFrontend.Compile(SchemaSamples.Full);

        Assert.True(result.IsValid);
        Assert.Empty(result.Diagnostics);
        var document = result.Document;
        Assert.NotNull(document);
        Assert.Equal("crybits.net.protocol", document!.Package);
        Assert.Equal(7, document.Declarations.Count);
    }

    [Fact]
    public void Compile_ValidSchema_CanonicalTextReparses()
    {
        var result = SchemaFrontend.Compile(SchemaSamples.Full);

        Assert.True(result.IsValid);
        string text = SchemaCanonicalizer.Canonicalize(result.Document!);
        var reparsed = SchemaFrontend.Compile(text);

        Assert.True(reparsed.IsValid);
        Assert.Equal(text, SchemaCanonicalizer.Canonicalize(reparsed.Document!));
    }

    [Fact]
    public void Compile_ParseError_ReturnsNoDocument()
    {
        var result = SchemaFrontend.Compile("enum A { X = ; }");

        Assert.False(result.IsValid);
        Assert.Null(result.Document);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == SchemaDiagnosticCodes.ParseExpectedNumber);
    }

    [Fact]
    public void Compile_ValidationError_ReturnsNoDocument()
    {
        var result = SchemaFrontend.Compile("message A(id = 0) { }");

        Assert.False(result.IsValid);
        Assert.Null(result.Document);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == SchemaDiagnosticCodes.IdZero);
    }

    [Fact]
    public void Compile_MissingId_ReturnsNoDocument()
    {
        var result = SchemaFrontend.Compile("command A() { }");

        Assert.False(result.IsValid);
        Assert.Null(result.Document);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == SchemaDiagnosticCodes.IdMissing);
    }

    [Fact]
    public void Compile_InvalidDefault_ReturnsNoDocument()
    {
        var result = SchemaFrontend.Compile("message A(id = 1) { 1: bool b = 2; }");

        Assert.False(result.IsValid);
        Assert.Null(result.Document);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == SchemaDiagnosticCodes.FieldInvalidDefault);
    }

    [Fact]
    public void Compile_Diagnostics_AreSortedBySourcePosition()
    {
        var result = SchemaFrontend.Compile("message A(id = 0) { 1: Missing x; }");

        Assert.False(result.IsValid);
        Assert.Equal(2, result.Diagnostics.Count);
        for (int i = 1; i < result.Diagnostics.Count; i++)
        {
            Assert.True(result.Diagnostics[i - 1].Span.Start <= result.Diagnostics[i].Span.Start);
        }
    }

    [Fact]
    public void Compile_NullText_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => SchemaFrontend.Compile(null!));
    }
}
