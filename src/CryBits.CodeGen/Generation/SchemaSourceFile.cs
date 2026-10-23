using System;

namespace CryBits.CodeGen.Generation;

/// <summary>
/// One <c>.cbs</c> additional file together with its source text. Instances are
/// compared by value so the incremental pipeline can cache unchanged inputs.
/// </summary>
internal sealed class SchemaSourceFile : IEquatable<SchemaSourceFile>
{
    /// <summary>Initializes a schema source file.</summary>
    /// <param name="path">Full path of the additional file.</param>
    /// <param name="text">Source text of the file; empty when the compiler cannot read it.</param>
    internal SchemaSourceFile(string path, string text)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Text = text ?? throw new ArgumentNullException(nameof(text));
    }

    /// <summary>Full path of the additional file.</summary>
    internal string Path { get; }

    /// <summary>Source text of the file.</summary>
    internal string Text { get; }

    /// <summary>Returns whether a path names a schema file.</summary>
    /// <param name="path">Candidate path.</param>
    /// <returns><see langword="true"/> when the path ends in <c>.cbs</c>.</returns>
    internal static bool IsSchemaPath(string path)
    {
        return path != null && path.EndsWith(".cbs", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public bool Equals(SchemaSourceFile? other)
    {
        return other is not null
            && string.Equals(Path, other.Path, StringComparison.Ordinal)
            && string.Equals(Text, other.Text, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return Equals(obj as SchemaSourceFile);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            return (StringComparer.Ordinal.GetHashCode(Path) * 397) ^ StringComparer.Ordinal.GetHashCode(Text);
        }
    }
}
