using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Tests.Validation;

/// <summary>Assertion helpers shared by the validation tests.</summary>
internal static class ValidationAssertions
{
    /// <summary>Asserts that a report contains a diagnostic with the requested code.</summary>
    /// <param name="report">The report to inspect.</param>
    /// <param name="code">The stable code to look for.</param>
    /// <param name="severity">The expected severity, or <see langword="null"/> for any.</param>
    /// <param name="source">The expected source, or <see langword="null"/> for any.</param>
    /// <returns>The first matching diagnostic.</returns>
    public static Diagnostic AssertContains(
        ValidationReport report,
        string code,
        DiagnosticSeverity? severity = null,
        string? source = null
    )
    {
        foreach (var diagnostic in report.Diagnostics)
        {
            if (
                diagnostic.Code != code
                || (severity is not null && diagnostic.Severity != severity)
                || (source is not null && diagnostic.Source != source)
            )
            {
                continue;
            }

            return diagnostic;
        }

        Assert.Fail(
            $"Expected a diagnostic with code '{code}'"
                + (severity is null ? string.Empty : $", severity '{severity}'")
                + (source is null ? string.Empty : $", source '{source}'")
                + $", but the report contained: {Describe(report)}"
        );
        return default;
    }

    /// <summary>Asserts that a report holds no diagnostic with the requested code.</summary>
    /// <param name="report">The report to inspect.</param>
    /// <param name="code">The stable code that must be absent.</param>
    public static void AssertDoesNotContain(ValidationReport report, string code)
    {
        foreach (var diagnostic in report.Diagnostics)
        {
            if (diagnostic.Code == code)
            {
                Assert.Fail(
                    $"Did not expect a diagnostic with code '{code}', but the report contained: {Describe(report)}"
                );
            }
        }
    }

    /// <summary>Asserts that the diagnostics follow the canonical severity, code, source order.</summary>
    /// <param name="diagnostics">The diagnostics to check.</param>
    public static void AssertCanonicalOrder(IReadOnlyList<Diagnostic> diagnostics)
    {
        for (var i = 1; i < diagnostics.Count; i++)
        {
            var previous = diagnostics[i - 1];
            var current = diagnostics[i];

            var severity = ((int)previous.Severity).CompareTo((int)current.Severity);
            Assert.True(
                severity >= 0,
                $"Diagnostic {i} '{current.Code}' is more severe than its predecessor '{previous.Code}'."
            );

            if (severity > 0)
            {
                continue;
            }

            var code = string.CompareOrdinal(previous.Code, current.Code);
            Assert.True(code <= 0, $"Diagnostic {i} code '{current.Code}' sorts before '{previous.Code}'.");
        }
    }

    private static string Describe(ValidationReport report) =>
        report.Diagnostics.Count == 0
            ? "<empty>"
            : string.Join(
                "; ",
                report.Diagnostics.Select(diagnostic =>
                    FormattableString.Invariant($"{diagnostic.Severity} {diagnostic.Code} @ {diagnostic.Source}")
                )
            );
}
