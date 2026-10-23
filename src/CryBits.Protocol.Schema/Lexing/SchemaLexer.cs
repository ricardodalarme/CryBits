using CryBits.Protocol.Schema.Model;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace CryBits.Protocol.Schema.Lexing;

/// <summary>
/// Hand-written lexer for <c>.cbs</c> schema text. The lexer never throws for
/// malformed input: invalid characters and unterminated comments are reported as
/// diagnostics and the scan continues.
/// </summary>
public sealed class SchemaLexer
{
    private readonly string _text;
    private readonly List<SchemaToken> _tokens = new();
    private readonly List<SchemaDiagnostic> _diagnostics = new();
    private int _position;
    private int _line = 1;
    private int _column = 1;

    /// <summary>Initializes a new lexer for the given source text.</summary>
    /// <param name="text">Schema source text. LF and CRLF line endings are both supported.</param>
    public SchemaLexer(string text)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
    }

    /// <summary>Diagnostics reported by the most recent <see cref="Tokenize"/> call.</summary>
    public IReadOnlyList<SchemaDiagnostic> Diagnostics => _diagnostics.ToArray();

    /// <summary>Scans the whole source text. Safe to call repeatedly; each call restarts.</summary>
    /// <returns>Tokens in source order, terminated by exactly one end-of-file token.</returns>
    public IReadOnlyList<SchemaToken> Tokenize()
    {
        _tokens.Clear();
        _diagnostics.Clear();
        _position = 0;
        _line = 1;
        _column = 1;

        while (_position < _text.Length)
        {
            char current = _text[_position];

            if (IsWhitespace(current))
            {
                Advance();
                continue;
            }

            if (current == '/')
            {
                char next = Peek(1);
                if (next == '/')
                {
                    SkipLineComment();
                    continue;
                }

                if (next == '*')
                {
                    SkipBlockComment();
                    continue;
                }
            }

            int start = _position;
            int line = _line;
            int column = _column;

            if (IsIdentifierStart(current))
            {
                ScanIdentifier(start, line, column);
                continue;
            }

            if (current >= '0' && current <= '9')
            {
                ScanNumber(start, line, column);
                continue;
            }

            SchemaTokenKind punctuation;
            if (TryGetPunctuation(current, out punctuation))
            {
                Advance();
                _tokens.Add(new SchemaToken(punctuation, current.ToString(), new SourceSpan(start, 1, line, column), 0));
                continue;
            }

            _diagnostics.Add(new SchemaDiagnostic(
                SchemaDiagnosticCodes.LexUnexpectedCharacter,
                SchemaSeverity.Error,
                "Unexpected character " + DescribeCharacter(current) + ".",
                new SourceSpan(start, 1, line, column)));
            Advance();
            _tokens.Add(new SchemaToken(SchemaTokenKind.Error, current.ToString(), new SourceSpan(start, 1, line, column), 0));
        }

        _tokens.Add(new SchemaToken(SchemaTokenKind.EndOfFile, string.Empty, new SourceSpan(_position, 0, _line, _column), 0));
        return _tokens.ToArray();
    }

    private char Peek(int offset)
    {
        int index = _position + offset;
        return index < _text.Length ? _text[index] : '\0';
    }

    private void Advance()
    {
        char current = _text[_position];
        _position++;

        if (current == '\r')
        {
            if (_position < _text.Length && _text[_position] == '\n')
            {
                _position++;
            }

            _line++;
            _column = 1;
        }
        else if (current == '\n')
        {
            _line++;
            _column = 1;
        }
        else
        {
            _column++;
        }
    }

    private void ScanIdentifier(int start, int line, int column)
    {
        while (_position < _text.Length && IsIdentifierPart(_text[_position]))
        {
            Advance();
        }

        int length = _position - start;
        _tokens.Add(new SchemaToken(
            SchemaTokenKind.Identifier,
            _text.Substring(start, length),
            new SourceSpan(start, length, line, column),
            0));
    }

    private void ScanNumber(int start, int line, int column)
    {
        long value = 0;
        bool overflow = false;

        while (_position < _text.Length && _text[_position] >= '0' && _text[_position] <= '9')
        {
            int digit = _text[_position] - '0';
            if (value > (long.MaxValue - digit) / 10)
            {
                overflow = true;
            }
            else
            {
                value = (value * 10) + digit;
            }

            Advance();
        }

        int length = _position - start;
        var span = new SourceSpan(start, length, line, column);
        if (overflow)
        {
            value = long.MaxValue;
            _diagnostics.Add(new SchemaDiagnostic(
                SchemaDiagnosticCodes.LexNumberTooLarge,
                SchemaSeverity.Error,
                "Numeric literal is too large.",
                span));
        }

        _tokens.Add(new SchemaToken(SchemaTokenKind.Number, _text.Substring(start, length), span, value, overflow));
    }

    private void SkipLineComment()
    {
        Advance();
        Advance();
        while (_position < _text.Length && _text[_position] != '\n' && _text[_position] != '\r')
        {
            Advance();
        }
    }

    private void SkipBlockComment()
    {
        int start = _position;
        int line = _line;
        int column = _column;
        Advance();
        Advance();

        while (_position < _text.Length)
        {
            if (_text[_position] == '*' && Peek(1) == '/')
            {
                Advance();
                Advance();
                return;
            }

            Advance();
        }

        _diagnostics.Add(new SchemaDiagnostic(
            SchemaDiagnosticCodes.LexUnterminatedComment,
            SchemaSeverity.Error,
            "Block comment is not terminated.",
            new SourceSpan(start, 2, line, column)));
    }

    private static bool IsWhitespace(char value)
    {
        return value == ' ' || value == '\t' || value == '\r' || value == '\n' || value == '\f' || value == '\v';
    }

    private static bool IsIdentifierStart(char value)
    {
        return (value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z') || value == '_';
    }

    private static bool IsIdentifierPart(char value)
    {
        return IsIdentifierStart(value) || (value >= '0' && value <= '9');
    }

    private static bool TryGetPunctuation(char value, out SchemaTokenKind kind)
    {
        switch (value)
        {
            case '{':
                kind = SchemaTokenKind.OpenBrace;
                return true;
            case '}':
                kind = SchemaTokenKind.CloseBrace;
                return true;
            case '(':
                kind = SchemaTokenKind.OpenParen;
                return true;
            case ')':
                kind = SchemaTokenKind.CloseParen;
                return true;
            case '<':
                kind = SchemaTokenKind.LessThan;
                return true;
            case '>':
                kind = SchemaTokenKind.GreaterThan;
                return true;
            case ',':
                kind = SchemaTokenKind.Comma;
                return true;
            case ';':
                kind = SchemaTokenKind.Semicolon;
                return true;
            case ':':
                kind = SchemaTokenKind.Colon;
                return true;
            case '=':
                kind = SchemaTokenKind.Equals;
                return true;
            case '-':
                kind = SchemaTokenKind.Minus;
                return true;
            case '|':
                kind = SchemaTokenKind.Pipe;
                return true;
            case '.':
                kind = SchemaTokenKind.Dot;
                return true;
            default:
                kind = SchemaTokenKind.Error;
                return false;
        }
    }

    private static string DescribeCharacter(char value)
    {
        if (value >= ' ' && value <= '~')
        {
            return "'" + value.ToString() + "'";
        }

        return "U+" + ((int)value).ToString("X4", CultureInfo.InvariantCulture);
    }
}
