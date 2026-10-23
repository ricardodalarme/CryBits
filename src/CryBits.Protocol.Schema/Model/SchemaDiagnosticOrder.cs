using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Model;

/// <summary>
/// Canonical ordering for diagnostic sequences produced by the schema toolchain.
/// Results are ordered by source position, then by stable diagnostic code, so
/// consumers can rely on a deterministic sequence.
/// </summary>
internal static class SchemaDiagnosticOrder
{
    internal static void Sort(List<SchemaDiagnostic> diagnostics)
    {
        diagnostics.Sort(Compare);
    }

    internal static int Compare(SchemaDiagnostic left, SchemaDiagnostic right)
    {
        if (ReferenceEquals(left, right))
        {
            return 0;
        }

        int result = left.Span.Start.CompareTo(right.Span.Start);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Code, right.Code);
        if (result != 0)
        {
            return result;
        }

        result = left.Span.Length.CompareTo(right.Span.Length);
        if (result != 0)
        {
            return result;
        }

        result = left.Span.Line.CompareTo(right.Span.Line);
        if (result != 0)
        {
            return result;
        }

        result = left.Span.Column.CompareTo(right.Span.Column);
        if (result != 0)
        {
            return result;
        }

        return string.CompareOrdinal(left.Message, right.Message);
    }
}
