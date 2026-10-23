using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace CryBits.CodeGen.Tests.Harness;

/// <summary>An in-memory <c>.cbs</c> additional file.</summary>
internal sealed class InMemoryAdditionalText : AdditionalText
{
    private readonly SourceText _text;

    internal InMemoryAdditionalText(string path, string text)
    {
        Path = path;
        _text = SourceText.From(text, System.Text.Encoding.UTF8);
    }

    /// <inheritdoc />
    public override string Path { get; }

    /// <inheritdoc />
    public override SourceText GetText(System.Threading.CancellationToken cancellationToken = default)
    {
        return _text;
    }
}
