using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CryBits.Cli.AgentRuns;

/// <summary>One deduplicated problem found during an agent test run (E17-08).</summary>
/// <param name="Fingerprint">Stable normalized key used to merge duplicate reports.</param>
/// <param name="Category">Problem category, such as <c>gameplay</c>, <c>authoring</c> or <c>budget</c>.</param>
/// <param name="Title">Short problem title.</param>
/// <param name="Summary">Detailed error or invariant failure message.</param>
/// <param name="Steps">Ordered steps that led to the problem.</param>
/// <param name="RecordingPath">Path to a saved replayable recording, when available.</param>
/// <param name="PicturePath">Path to a saved screenshot PNG, when available.</param>
/// <param name="Occurrences">How many times this problem occurred across missions.</param>
/// <param name="SeenInMissions">Distinct mission ids that encountered this problem.</param>
public sealed record AgentProblem(
    string Fingerprint,
    string Category,
    string Title,
    string Summary,
    IReadOnlyList<string> Steps,
    string? RecordingPath,
    string? PicturePath,
    int Occurrences,
    IReadOnlyList<string> SeenInMissions
);

/// <summary>Execution summary of one mission inside an agent test run.</summary>
/// <param name="MissionId">The mission slug.</param>
/// <param name="Name">Human-readable mission name.</param>
/// <param name="Succeeded">Whether the mission finished without problems or budget exhaustion.</param>
/// <param name="BudgetExceeded">Whether the mission stopped due to time, cost or step limits.</param>
/// <param name="BudgetReason">Which limit stopped the mission, when any.</param>
/// <param name="StepsExecuted">How many actions the mission ran.</param>
/// <param name="DurationMs">Elapsed wall-clock time in milliseconds.</param>
/// <param name="CostUsd">Estimated spend in USD.</param>
/// <param name="ProblemsFound">Raw count of problems observed in this mission before deduplication.</param>
/// <param name="RecordingPath">Recording saved for this mission, when captured.</param>
public sealed record AgentMissionOutcome(
    string MissionId,
    string Name,
    bool Succeeded,
    bool BudgetExceeded,
    string? BudgetReason,
    int StepsExecuted,
    long DurationMs,
    decimal CostUsd,
    int ProblemsFound,
    string? RecordingPath
);

/// <summary>The full report produced by one scheduled or manual agent test run.</summary>
/// <param name="Game">Relative or absolute game folder tested.</param>
/// <param name="Seed">Deterministic world seed used.</param>
/// <param name="StartedUtc">When the run began (UTC).</param>
/// <param name="DurationMs">Total elapsed duration in milliseconds.</param>
/// <param name="TotalCostUsd">Total estimated spend across all missions.</param>
/// <param name="Missions">Per-mission outcomes.</param>
/// <param name="Problems">Deduplicated problems with steps, recordings and pictures.</param>
public sealed record AgentRunReport(
    string Game,
    ulong Seed,
    DateTimeOffset StartedUtc,
    long DurationMs,
    decimal TotalCostUsd,
    IReadOnlyList<AgentMissionOutcome> Missions,
    IReadOnlyList<AgentProblem> Problems
)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Writes both <c>report.json</c> and <c>report.md</c> into <paramref name="outputDirectory"/>.</summary>
    /// <param name="outputDirectory">Destination folder.</param>
    /// <returns>The written JSON and Markdown file paths.</returns>
    public (string JsonPath, string MarkdownPath) Save(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var jsonPath = Path.Combine(outputDirectory, "report.json");
        var mdPath = Path.Combine(outputDirectory, "report.md");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(this, JsonOptions) + "\n");
        File.WriteAllText(mdPath, ToMarkdown());
        return (jsonPath, mdPath);
    }

    /// <summary>Renders the report as readable Markdown.</summary>
    public string ToMarkdown()
    {
        var text = new StringBuilder();
        text.AppendLine("# Agent Test Run Report");
        text.AppendLine();
        text.AppendLine(FormattableString.Invariant($"- **Game:** `{Game}`"));
        text.AppendLine(FormattableString.Invariant($"- **Seed:** `{Seed}`"));
        text.AppendLine(FormattableString.Invariant($"- **Started (UTC):** {StartedUtc:O}"));
        text.AppendLine(FormattableString.Invariant($"- **Duration:** {DurationMs} ms"));
        text.AppendLine(FormattableString.Invariant($"- **Total cost:** ${TotalCostUsd:0.0000}"));
        text.AppendLine(FormattableString.Invariant($"- **Unique problems:** {Problems.Count}"));
        text.AppendLine();
        text.AppendLine("## Missions");
        text.AppendLine();
        text.AppendLine("| Mission | Status | Steps | Duration | Cost | Problems |");
        text.AppendLine("|---|---|---:|---:|---:|---:|");
        foreach (var mission in Missions)
        {
            var status =
                mission.BudgetExceeded ? $"Budget exceeded ({mission.BudgetReason})"
                : mission.Succeeded ? "Pass"
                : "Problems found";
            text.AppendLine(
                FormattableString.Invariant(
                    $"| `{mission.MissionId}` | {status} | {mission.StepsExecuted} | {mission.DurationMs} ms | ${mission.CostUsd:0.0000} | {mission.ProblemsFound} |"
                )
            );
        }

        text.AppendLine();
        text.AppendLine("## Problems");
        text.AppendLine();
        if (Problems.Count == 0)
        {
            text.AppendLine("No problems found.");
            return text.ToString();
        }

        for (var i = 0; i < Problems.Count; i++)
        {
            var problem = Problems[i];
            text.AppendLine(FormattableString.Invariant($"### {i + 1}. {problem.Title}"));
            text.AppendLine();
            text.AppendLine(FormattableString.Invariant($"- **Fingerprint:** `{problem.Fingerprint}`"));
            text.AppendLine(FormattableString.Invariant($"- **Category:** `{problem.Category}`"));
            text.AppendLine(
                FormattableString.Invariant(
                    $"- **Occurrences:** {problem.Occurrences} (missions: {string.Join(", ", problem.SeenInMissions)})"
                )
            );
            text.AppendLine(FormattableString.Invariant($"- **Summary:** {problem.Summary}"));
            if (!string.IsNullOrWhiteSpace(problem.RecordingPath))
            {
                text.AppendLine(FormattableString.Invariant($"- **Recording:** `{problem.RecordingPath}`"));
            }

            if (!string.IsNullOrWhiteSpace(problem.PicturePath))
            {
                text.AppendLine(FormattableString.Invariant($"- **Picture:** `{problem.PicturePath}`"));
            }

            if (problem.Steps.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("Steps:");
                for (var s = 0; s < problem.Steps.Count; s++)
                {
                    text.AppendLine(FormattableString.Invariant($"{s + 1}. {problem.Steps[s]}"));
                }
            }

            text.AppendLine();
        }

        return text.ToString();
    }
}

/// <summary>Computes normalized problem fingerprints and merges duplicate findings across missions.</summary>
public static partial class AgentProblemDeduplicator
{
    /// <summary>Computes a stable fingerprint for a problem so volatile numbers and ids do not split duplicates.</summary>
    /// <param name="category">Problem category.</param>
    /// <param name="title">Problem title.</param>
    /// <param name="summary">Problem message.</param>
    /// <returns>A 12-character lowercase hex fingerprint.</returns>
    public static string Fingerprint(string category, string title, string summary)
    {
        var normalized = Normalize($"{category}|{title}|{summary}");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexStringLower(hash)[..12];
    }

    /// <summary>Merges raw problems sharing the same normalized fingerprint.</summary>
    /// <param name="raw">Raw problems captured during one or more missions.</param>
    /// <returns>Deduplicated problems ordered by occurrences descending, then fingerprint.</returns>
    public static IReadOnlyList<AgentProblem> Merge(IEnumerable<AgentProblem> raw)
    {
        var merged = new Dictionary<string, AgentProblem>(StringComparer.Ordinal);
        foreach (var item in raw)
        {
            var key = string.IsNullOrWhiteSpace(item.Fingerprint)
                ? Fingerprint(item.Category, item.Title, item.Summary)
                : item.Fingerprint;
            if (!merged.TryGetValue(key, out var existing))
            {
                merged[key] = item with
                {
                    Fingerprint = key,
                    Occurrences = Math.Max(1, item.Occurrences),
                    SeenInMissions = item
                        .SeenInMissions.Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal)
                        .ToArray(),
                };
                continue;
            }

            // Keep the shortest repro steps while preserving any recording and picture we captured.
            var bestSteps =
                item.Steps.Count > 0 && (existing.Steps.Count == 0 || item.Steps.Count < existing.Steps.Count)
                    ? item.Steps
                    : existing.Steps;
            var recording = existing.RecordingPath ?? item.RecordingPath;
            var picture = existing.PicturePath ?? item.PicturePath;
            string[] missions =
            [
                .. existing
                    .SeenInMissions.Concat(item.SeenInMissions)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ];

            merged[key] = existing with
            {
                Steps = bestSteps,
                RecordingPath = recording,
                PicturePath = picture,
                Occurrences = existing.Occurrences + Math.Max(1, item.Occurrences),
                SeenInMissions = missions,
            };
        }

        return merged
            .Values.OrderByDescending(static p => p.Occurrences)
            .ThenBy(static p => p.Fingerprint, StringComparer.Ordinal)
            .ToArray();
    }

    private static string Normalize(string input)
    {
        var text = input.Trim().ToLowerInvariant();
        text = GuidPattern().Replace(text, "<id>");
        text = HexPattern().Replace(text, "<hex>");
        text = NumberPattern().Replace(text, "<n>");
        text = WhitespacePattern().Replace(text, " ");
        return text;
    }

    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")]
    private static partial Regex GuidPattern();

    [GeneratedRegex("0x[0-9a-f]+")]
    private static partial Regex HexPattern();

    [GeneratedRegex("\\b\\d+(\\.\\d+)?\\b")]
    private static partial Regex NumberPattern();

    [GeneratedRegex("\\s+")]
    private static partial Regex WhitespacePattern();
}
