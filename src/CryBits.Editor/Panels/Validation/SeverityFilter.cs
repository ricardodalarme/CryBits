using CryBits.Core.Diagnostics;

namespace CryBits.Editor.Panels.Validation;

/// <summary>Which severities the table shows, with how many problems that is.</summary>
/// <param name="Only">The severity shown, or <see langword="null"/> for all.</param>
/// <param name="Count">How many problems have it.</param>
public sealed record SeverityFilter(DiagnosticSeverity? Only, int Count)
{
    /// <summary>The long name, as the list says it.</summary>
    public string Title => Only is null ? "All problems" : $"{Only}s";

    /// <summary>The short name, as the segment says it.</summary>
    public string Short => Only is null ? "All" : Title;

    /// <inheritdoc />
    public override string ToString() => Short;
}
