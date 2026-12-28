using System.Collections.Immutable;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Diagnostics;

/// <summary>
/// Collects compiler diagnostics, merges validation diagnostics, and orders the final sequence.
/// </summary>
/// <remarks>
/// <para>
/// The bag is a mutable builder owned by one compile. It never throws for invalid content: every
/// problem becomes a <see cref="Diagnostic"/>. The final sequence is deduplicated and sorted by
/// severity (errors first), then code, source, and message — the same canonical order content
/// validation uses — so two compiles of the same workspace report the same diagnostics in the same
/// order.
/// </para>
/// <para>
/// A diagnostic message carries its suggested fix as a trailing <c>Fix:</c> sentence because the
/// shared <see cref="Diagnostic"/> contract has no separate fix field. The wording is invariant text.
/// </para>
/// </remarks>
internal sealed class CompileDiagnosticBag
{
    private readonly List<Diagnostic> _items = [];

    /// <summary>The number of diagnostics collected so far.</summary>
    internal int Count => _items.Count;

    /// <summary>Returns <see langword="true"/> when at least one error was collected.</summary>
    internal bool HasErrors
    {
        get
        {
            foreach (var diagnostic in _items)
            {
                if (diagnostic.Severity == DiagnosticSeverity.Error)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>The number of error diagnostics collected so far.</summary>
    internal int ErrorCount
    {
        get
        {
            var count = 0;
            foreach (var diagnostic in _items)
            {
                if (diagnostic.Severity == DiagnosticSeverity.Error)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>The number of warning diagnostics collected so far.</summary>
    internal int WarningCount
    {
        get
        {
            var count = 0;
            foreach (var diagnostic in _items)
            {
                if (diagnostic.Severity == DiagnosticSeverity.Warning)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Adds one blocking diagnostic.</summary>
    /// <param name="code">The stable code.</param>
    /// <param name="message">The human-readable message.</param>
    /// <param name="source">The document, entry, or asset the diagnostic belongs to.</param>
    /// <param name="fix">The suggested fix appended to the message.</param>
    internal void Error(string code, string message, string? source, string fix) =>
        _items.Add(new Diagnostic(code, DiagnosticSeverity.Error, WithFix(message, fix), source));

    /// <summary>Adds one non-blocking diagnostic.</summary>
    /// <param name="code">The stable code.</param>
    /// <param name="message">The human-readable message.</param>
    /// <param name="source">The document, entry, or asset the diagnostic belongs to.</param>
    /// <param name="fix">The suggested fix appended to the message.</param>
    internal void Warning(string code, string message, string? source, string fix) =>
        _items.Add(new Diagnostic(code, DiagnosticSeverity.Warning, WithFix(message, fix), source));

    /// <summary>Adds every diagnostic of a validation report.</summary>
    /// <param name="diagnostics">The diagnostics to merge.</param>
    internal void AddRange(IEnumerable<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        _items.AddRange(diagnostics);
    }

    /// <summary>Returns the deduplicated, canonically ordered diagnostics.</summary>
    /// <returns>The final immutable diagnostic sequence.</returns>
    internal ImmutableArray<Diagnostic> ToImmutableSorted()
    {
        var unique = new Dictionary<DiagnosticKey, Diagnostic>(_items.Count);
        foreach (var diagnostic in _items)
        {
            unique.TryAdd(DiagnosticKey.From(diagnostic), diagnostic);
        }

        var ordered = new Diagnostic[unique.Count];
        var index = 0;
        foreach (var diagnostic in unique.Values)
        {
            ordered[index++] = diagnostic;
        }

        Array.Sort(ordered, Compare);
        return ImmutableArray.Create(ordered);
    }

    /// <summary>Appends the suggested fix to a message.</summary>
    /// <param name="message">The diagnostic message.</param>
    /// <param name="fix">The suggested fix.</param>
    /// <returns>The message with the fix sentence.</returns>
    private static string WithFix(string message, string fix) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{message} Fix: {fix}");

    /// <summary>Orders two diagnostics by severity, code, source, and message.</summary>
    private static int Compare(Diagnostic left, Diagnostic right)
    {
        var result = ((int)right.Severity).CompareTo((int)left.Severity);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Code, right.Code);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Source, right.Source);
        return result != 0 ? result : string.CompareOrdinal(left.Message, right.Message);
    }

    /// <summary>The identity used to drop exact duplicates produced by two passes.</summary>
    private readonly record struct DiagnosticKey(
        string Code,
        DiagnosticSeverity Severity,
        string Message,
        string? Source
    )
    {
        /// <summary>Builds the key of a diagnostic.</summary>
        internal static DiagnosticKey From(Diagnostic diagnostic) =>
            new(diagnostic.Code, diagnostic.Severity, diagnostic.Message, diagnostic.Source);
    }
}
