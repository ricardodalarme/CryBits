using CryBits.Protocol.Schema.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace CryBits.CodeGen.Generation;

/// <summary>Maps schema source spans onto Roslyn source locations.</summary>
internal static class DiagnosticLocations
{
    /// <summary>Creates a location for a schema source span.</summary>
    /// <param name="file">Schema file that owns the span.</param>
    /// <param name="span">Schema span reported by the schema toolchain.</param>
    /// <returns>A location anchored at <paramref name="span"/> inside <paramref name="file"/>.</returns>
    internal static Location FromSpan(SchemaSourceFile file, SourceSpan span)
    {
        string text = file.Text ?? string.Empty;
        int start = span.Start;
        if (start < 0 || start > text.Length)
        {
            start = 0;
        }

        int length = span.Length;
        if (length < 0)
        {
            length = 0;
        }

        if (start + length > text.Length)
        {
            length = text.Length - start;
        }

        int line = span.Line > 0 ? span.Line - 1 : 0;
        int column = span.Column > 0 ? span.Column - 1 : 0;
        var startPosition = new LinePosition(line, column);
        var endPosition = ComputeEnd(text, start, length, line, column);

        return Location.Create(file.Path, new TextSpan(start, length), new LinePositionSpan(startPosition, endPosition));
    }

    private static LinePosition ComputeEnd(string text, int start, int length, int line, int column)
    {
        int end = start + length;
        for (int i = start; i < end; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                column = 0;
            }
            else
            {
                column++;
            }
        }

        return new LinePosition(line, column);
    }
}
