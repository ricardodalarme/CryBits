namespace CryBits.Protocol.Schema.Lexing;

/// <summary>The kind of a schema token.</summary>
public enum SchemaTokenKind
{
    /// <summary>End of input.</summary>
    EndOfFile = 0,

    /// <summary>An identifier or keyword.</summary>
    Identifier = 1,

    /// <summary>A decimal numeric literal.</summary>
    Number = 2,

    /// <summary>The <c>{</c> punctuation token.</summary>
    OpenBrace = 3,

    /// <summary>The <c>}</c> punctuation token.</summary>
    CloseBrace = 4,

    /// <summary>The <c>(</c> punctuation token.</summary>
    OpenParen = 5,

    /// <summary>The <c>)</c> punctuation token.</summary>
    CloseParen = 6,

    /// <summary>The <c>&lt;</c> punctuation token.</summary>
    LessThan = 7,

    /// <summary>The <c>&gt;</c> punctuation token.</summary>
    GreaterThan = 8,

    /// <summary>The <c>,</c> punctuation token.</summary>
    Comma = 9,

    /// <summary>The <c>;</c> punctuation token.</summary>
    Semicolon = 10,

    /// <summary>The <c>:</c> punctuation token.</summary>
    Colon = 11,

    /// <summary>The <c>=</c> punctuation token.</summary>
    Equals = 12,

    /// <summary>The <c>-</c> punctuation token.</summary>
    Minus = 13,

    /// <summary>The <c>|</c> punctuation token.</summary>
    Pipe = 14,

    /// <summary>The <c>.</c> punctuation token.</summary>
    Dot = 15,

    /// <summary>A character that could not start any token. The lexer also reports a diagnostic.</summary>
    Error = 16,
}
