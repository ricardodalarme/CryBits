using CryBits.Protocol.Schema.Lexing;
using CryBits.Protocol.Schema.Model;

namespace CryBits.Networking.Tests.Schema;

/// <summary>Lexer tests covering tokens, comments, line endings, and locations.</summary>
public sealed class SchemaLexerTests
{
    [Fact]
    public void Tokenize_IdentifiersNumbersAndPunctuation_ProducesExpectedKinds()
    {
        var lexer = new SchemaLexer("message Foo(id = 12, channel = bulk)");
        var tokens = lexer.Tokenize();

        Assert.Empty(lexer.Diagnostics);
        Assert.Equal(
            new[]
            {
                SchemaTokenKind.Identifier,
                SchemaTokenKind.Identifier,
                SchemaTokenKind.OpenParen,
                SchemaTokenKind.Identifier,
                SchemaTokenKind.Equals,
                SchemaTokenKind.Number,
                SchemaTokenKind.Comma,
                SchemaTokenKind.Identifier,
                SchemaTokenKind.Equals,
                SchemaTokenKind.Identifier,
                SchemaTokenKind.CloseParen,
                SchemaTokenKind.EndOfFile,
            },
            tokens.Select(token => token.Kind));
        Assert.Equal("message", tokens[0].Text);
        Assert.Equal(12, tokens[5].NumberValue);
        Assert.Equal(1, tokens[5].Span.Line);
        Assert.Equal(18, tokens[5].Span.Column);
    }

    [Fact]
    public void Tokenize_TracksLineAndColumnAcrossLines()
    {
        var tokens = new SchemaLexer("enum\n  Foo").Tokenize();

        Assert.Equal(1, tokens[0].Span.Line);
        Assert.Equal(1, tokens[0].Span.Column);
        Assert.Equal(2, tokens[1].Span.Line);
        Assert.Equal(3, tokens[1].Span.Column);
        Assert.Equal(7, tokens[1].Span.Start);
    }

    [Fact]
    public void Tokenize_CrLf_ReportsSameLineAndColumnAsLf()
    {
        var lf = new SchemaLexer("enum A {\n  X = 1;\n}").Tokenize();
        var crlf = new SchemaLexer("enum A {\r\n  X = 1;\r\n}").Tokenize();

        Assert.Equal(lf.Count, crlf.Count);
        for (int i = 0; i < lf.Count; i++)
        {
            Assert.Equal(lf[i].Kind, crlf[i].Kind);
            Assert.Equal(lf[i].Text, crlf[i].Text);
            Assert.Equal(lf[i].Span.Line, crlf[i].Span.Line);
            Assert.Equal(lf[i].Span.Column, crlf[i].Span.Column);
        }
    }

    [Fact]
    public void Tokenize_Comments_AreSkipped()
    {
        var lexer = new SchemaLexer("// leading\nenum /* inline */ A { } // trailing");
        var tokens = lexer.Tokenize();

        Assert.Empty(lexer.Diagnostics);
        Assert.Equal(
            new[]
            {
                SchemaTokenKind.Identifier,
                SchemaTokenKind.Identifier,
                SchemaTokenKind.OpenBrace,
                SchemaTokenKind.CloseBrace,
                SchemaTokenKind.EndOfFile,
            },
            tokens.Select(token => token.Kind));
    }

    [Fact]
    public void Tokenize_UnterminatedBlockComment_ReportsDiagnosticWithoutThrowing()
    {
        var lexer = new SchemaLexer("enum A { /* never closed");
        var tokens = lexer.Tokenize();

        var diagnostic = Assert.Single(lexer.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.LexUnterminatedComment, diagnostic.Code);
        Assert.Equal(SchemaSeverity.Error, diagnostic.Severity);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(10, diagnostic.Span.Column);
        Assert.Equal(SchemaTokenKind.EndOfFile, tokens[tokens.Count - 1].Kind);
    }

    [Fact]
    public void Tokenize_UnexpectedCharacter_ProducesErrorTokenAndDiagnostic()
    {
        var lexer = new SchemaLexer("enum @ A");
        var tokens = lexer.Tokenize();

        var diagnostic = Assert.Single(lexer.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.LexUnexpectedCharacter, diagnostic.Code);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(6, diagnostic.Span.Column);
        Assert.Contains(tokens, token => token.Kind == SchemaTokenKind.Error);
    }

    [Fact]
    public void Tokenize_EmptyText_ProducesOnlyEndOfFile()
    {
        var lexer = new SchemaLexer(string.Empty);
        var tokens = lexer.Tokenize();

        Assert.Empty(lexer.Diagnostics);
        var token = Assert.Single(tokens);
        Assert.Equal(SchemaTokenKind.EndOfFile, token.Kind);
        Assert.Equal(1, token.Span.Line);
        Assert.Equal(1, token.Span.Column);
    }

    [Fact]
    public void Tokenize_IsRepeatable()
    {
        var lexer = new SchemaLexer("enum A { }");

        var first = lexer.Tokenize();
        var second = lexer.Tokenize();

        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first[0].Text, second[0].Text);
        Assert.Empty(lexer.Diagnostics);
    }

    [Fact]
    public void Tokenize_OverflowingNumber_MarksTokenAndReportsOnce()
    {
        var lexer = new SchemaLexer("99999999999999999999999999");
        var tokens = lexer.Tokenize();

        var diagnostic = Assert.Single(lexer.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.LexNumberTooLarge, diagnostic.Code);
        Assert.True(tokens[0].NumberOverflowed);
        Assert.NotEqual(0, tokens[0].Span.Length);
    }

    [Fact]
    public void Tokenize_NullText_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new SchemaLexer(null!));
    }

    [Fact]
    public void Tokenize_NumberToken_KeepsSourceText()
    {
        var tokens = new SchemaLexer("007").Tokenize();

        Assert.Equal(SchemaTokenKind.Number, tokens[0].Kind);
        Assert.Equal("007", tokens[0].Text);
        Assert.Equal(7, tokens[0].NumberValue);
    }
}
