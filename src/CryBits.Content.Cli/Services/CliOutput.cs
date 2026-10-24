using System.Text.Json;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Cli.Services;

/// <summary>Writes command results as stable JSON or compact human text.</summary>
/// <remarks>
/// JSON output is invariant and deterministic: properties are lower camel case, diagnostics keep the
/// compiler order, and no timestamp or host path is emitted. Scripts should prefer <c>--json</c>.
/// </remarks>
public static class CliOutput
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    /// <summary>Formats a build outcome.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="json">Whether to emit JSON.</param>
    /// <returns>The output text.</returns>
    public static string Format(ContentBuildOutcome outcome, bool json)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (json)
        {
            return JsonSerializer.Serialize(
                new
                {
                    success = outcome.Success,
                    exitCode = outcome.ExitCode,
                    revision = outcome.Revision.IsEmpty ? null : outcome.Revision.Value.ToString("D"),
                    bundleHash = outcome.BundleHash == CryBits.Core.Hashing.ContentHash.Empty
                        ? null
                        : outcome.BundleHash.ToHex(),
                    bundlePath = outcome.BundlePath,
                    diagnostics = outcome.Diagnostics.Select(ToDiagnostic).ToArray(),
                },
                JsonOptions);
        }

        var lines = new List<string>
        {
            outcome.Success ? "content build succeeded." : "content build failed.",
        };

        if (!outcome.Revision.IsEmpty)
        {
            lines.Add("revision: " + outcome.Revision.Value.ToString("D"));
        }

        if (outcome.BundleHash != CryBits.Core.Hashing.ContentHash.Empty)
        {
            lines.Add("bundle: " + outcome.BundleHash.ToHex());
        }

        if (outcome.BundlePath is { } path)
        {
            lines.Add("output: " + path);
        }

        foreach (var diagnostic in outcome.Diagnostics)
        {
            lines.Add(Format(diagnostic));
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Formats one diagnostic.</summary>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <returns>One stable line.</returns>
    public static string Format(Diagnostic diagnostic) =>
        FormattableString.Invariant(
            $"{Severity(diagnostic.Severity)} {diagnostic.Code} [{diagnostic.Source ?? "-"}]: {diagnostic.Message}");

    /// <summary>Formats any object as compact JSON.</summary>
    /// <typeparam name="T">The object type.</typeparam>
    /// <param name="value">The value.</param>
    /// <returns>The JSON text.</returns>
    public static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    private static object ToDiagnostic(Diagnostic diagnostic) =>
        new
        {
            code = diagnostic.Code,
            severity = Severity(diagnostic.Severity),
            message = diagnostic.Message,
            source = diagnostic.Source,
        };

    private static string Severity(DiagnosticSeverity severity) =>
        severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "info",
        };
}
