using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace CryBits.CodeGen.Tests.Harness;

/// <summary>An additional file the compiler cannot read as text.</summary>
internal sealed class UnreadableAdditionalText : AdditionalText
{
    internal UnreadableAdditionalText(string path)
    {
        Path = path;
    }

    /// <inheritdoc />
    public override string Path { get; }

    /// <inheritdoc />
    public override SourceText? GetText(System.Threading.CancellationToken cancellationToken = default)
    {
        return null;
    }
}
