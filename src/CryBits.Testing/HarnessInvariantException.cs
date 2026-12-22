using CryBits.Simulation.Harness.Invariants;
using System.Collections.Immutable;
using System.Text;

namespace CryBits.Simulation.Harness;

/// <summary>
/// The exception a harness run throws when a per-tick invariant check fails.
/// </summary>
/// <remarks>
/// The message is assembled from every observed violation, one line per violation, so a failing test reports
/// the category, the tick, the entity, and the observed state without a separate assertion helper. The
/// structured <see cref="Violations"/> array stays available for a test that wants to assert on a specific
/// category.
/// </remarks>
public sealed class HarnessInvariantException : InvalidOperationException
{
    /// <summary>Initializes the exception from the violations of one tick.</summary>
    /// <param name="violations">The observed violations. Must not be empty.</param>
    /// <exception cref="ArgumentException"><paramref name="violations"/> is empty.</exception>
    public HarnessInvariantException(ImmutableArray<InvariantViolation> violations)
        : base(BuildMessage(violations))
    {
        if (violations.IsDefaultOrEmpty)
        {
            throw new ArgumentException("The violation array must hold at least one violation.", nameof(violations));
        }

        Violations = violations;
    }

    /// <summary>Gets the violations that failed the tick.</summary>
    public ImmutableArray<InvariantViolation> Violations { get; }

    /// <summary>Builds the multi-line diagnostic message.</summary>
    private static string BuildMessage(ImmutableArray<InvariantViolation> violations)
    {
        if (violations.IsDefaultOrEmpty)
        {
            return "The harness observed an invariant violation.";
        }

        var text = new StringBuilder();
        text.Append(violations.Length);
        text.Append(" harness invariant violation(s) after the tick:");

        for (var index = 0; index < violations.Length; index++)
        {
            text.Append('\n');
            text.Append("  - ");
            text.Append(violations[index].ToString());
        }

        return text.ToString();
    }
}
