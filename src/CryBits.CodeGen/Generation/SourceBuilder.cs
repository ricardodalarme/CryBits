using System.Text;

namespace CryBits.CodeGen.Generation;

/// <summary>A deterministic, indentation-aware C# source builder.</summary>
internal sealed class SourceBuilder
{
    private const int IndentWidth = 4;

    private readonly StringBuilder _builder = new StringBuilder();
    private int _indent;

    /// <summary>Appends an indented line. An empty string appends a bare newline.</summary>
    /// <param name="text">Line content without indentation.</param>
    internal void Line(string text)
    {
        if (text.Length == 0)
        {
            _builder.Append('\n');
            return;
        }

        _builder.Append(' ', _indent * IndentWidth);
        _builder.Append(text);
        _builder.Append('\n');
    }

    /// <summary>Appends a blank line.</summary>
    internal void Blank()
    {
        _builder.Append('\n');
    }

    /// <summary>Increases the indentation level.</summary>
    internal void Indent()
    {
        _indent++;
    }

    /// <summary>Decreases the indentation level.</summary>
    internal void Outdent()
    {
        if (_indent > 0)
        {
            _indent--;
        }
    }

    /// <summary>Returns the accumulated source text.</summary>
    /// <returns>Generated C# source.</returns>
    public override string ToString()
    {
        return _builder.ToString();
    }
}
