using CryBits.Protocol.Schema.Model;
using System;

namespace CryBits.Protocol.Schema.Lexing;

/// <summary>A single schema token with its source location.</summary>
public readonly struct SchemaToken
{
    /// <summary>Initializes a new token.</summary>
    /// <param name="kind">Token kind.</param>
    /// <param name="text">Token text as it appears in source.</param>
    /// <param name="span">Source location.</param>
    /// <param name="numberValue">Numeric value for number tokens; zero otherwise.</param>
    /// <param name="numberOverflowed">
    /// <see langword="true"/> when the literal does not fit in a signed 64-bit integer and
    /// <paramref name="numberValue"/> is only a clamped placeholder.
    /// </param>
    public SchemaToken(
        SchemaTokenKind kind,
        string text,
        SourceSpan span,
        long numberValue,
        bool numberOverflowed = false)
    {
        Kind = kind;
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Span = span;
        NumberValue = numberValue;
        NumberOverflowed = numberOverflowed;
    }

    /// <summary>Token kind.</summary>
    public SchemaTokenKind Kind { get; }

    /// <summary>Token text as it appears in source.</summary>
    public string Text { get; }

    /// <summary>Source location.</summary>
    public SourceSpan Span { get; }

    /// <summary>Numeric value for number tokens; zero otherwise.</summary>
    public long NumberValue { get; }

    /// <summary>
    /// <see langword="true"/> when a numeric literal did not fit in a signed 64-bit
    /// integer. The lexer already reported <see cref="SchemaDiagnosticCodes.LexNumberTooLarge"/>
    /// and <see cref="NumberValue"/> is a clamped placeholder that must not be used.
    /// </summary>
    public bool NumberOverflowed { get; }

    /// <summary>Returns whether this token is an identifier with the exact given text.</summary>
    /// <param name="text">Identifier text to compare using ordinal comparison.</param>
    /// <returns><see langword="true"/> when the token is a matching identifier.</returns>
    public bool IsIdentifier(string text)
    {
        return Kind == SchemaTokenKind.Identifier && string.Equals(Text, text, StringComparison.Ordinal);
    }

    /// <summary>Returns a deterministic description of the token for diagnostics.</summary>
    /// <returns>A human-readable token description.</returns>
    public override string ToString()
    {
        switch (Kind)
        {
            case SchemaTokenKind.EndOfFile:
                return "end of file";
            case SchemaTokenKind.Identifier:
                return "identifier '" + Text + "'";
            case SchemaTokenKind.Number:
                return "number " + Text;
            case SchemaTokenKind.Error:
                return "invalid character '" + Text + "'";
            default:
                return "'" + Text + "'";
        }
    }
}
