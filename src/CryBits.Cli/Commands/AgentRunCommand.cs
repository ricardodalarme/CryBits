using System.ComponentModel;
using System.Globalization;
using CryBits.Cli.AgentRuns;
using CryBits.Cli.Mcp;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Settings for <c>crybits agent-run</c>.</summary>
public sealed class AgentRunSettings : CommandSettings
{
    /// <summary>The game project folder to test.</summary>
    [CommandOption("--game <PATH>")]
    [Description("Game project folder to test (default: samples/StarterGame)")]
    public string Game { get; init; } = Path.Combine("samples", "StarterGame");

    /// <summary>Mission slug to run, or <c>all</c>.</summary>
    [CommandOption("--mission <ID>")]
    [Description("Mission id to run (new-game-maker, new-player, trader, cheater, button-masher, or all)")]
    public string Mission { get; init; } = "all";

    /// <summary>Deterministic world seed.</summary>
    [CommandOption("--seed <SEED>")]
    [Description("World seed for gameplay missions (default: 7)")]
    public ulong Seed { get; init; } = 7;

    /// <summary>Output folder for the report and recordings.</summary>
    [CommandOption("--output <DIR>")]
    [Description("Directory where report.json, report.md and recordings are written")]
    public string? Output { get; init; }

    /// <summary>Optional per-mission time limit in seconds.</summary>
    [CommandOption("--time-limit <SECONDS>")]
    [Description("Override the per-mission time limit in seconds")]
    public int? TimeLimitSeconds { get; init; }

    /// <summary>Optional per-mission cost limit in USD.</summary>
    [CommandOption("--max-cost <USD>")]
    [Description("Override the per-mission cost limit in USD")]
    public decimal? MaxCostUsd { get; init; }

    /// <summary>Keep recordings even when a mission finds no problems.</summary>
    [CommandOption("--keep-recordings")]
    [Description("Save replayable recordings for every gameplay mission, even when no problem is found")]
    public bool KeepRecordings { get; init; }

    /// <summary>List available missions and their default budgets without running them.</summary>
    [CommandOption("--list")]
    [Description("List the built-in missions and their default time and cost limits")]
    public bool List { get; init; }
}

/// <summary><c>crybits agent-run</c>: runs scheduled exploratory agent test missions and writes a deduplicated report.</summary>
public sealed class AgentRunCommand(IAnsiConsole console) : AsyncCommand<AgentRunSettings>
{
    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        AgentRunSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (settings.List)
        {
            foreach (var mission in AgentMissionCatalog.All)
            {
                console.WriteLine(
                    FormattableString.Invariant(
                        $"{mission.Id, -16} time={mission.Budget.TimeLimit.TotalSeconds:0}s cost=${mission.Budget.MaxCostUsd:0.00} steps={mission.Budget.MaxSteps} — {mission.Description}"
                    )
                );
            }

            return 0;
        }

        IReadOnlyList<AgentMission> selected;
        if (string.Equals(settings.Mission, "all", StringComparison.OrdinalIgnoreCase))
        {
            selected = AgentMissionCatalog.All;
        }
        else if (AgentMissionCatalog.Find(settings.Mission) is { } found)
        {
            selected = [found];
        }
        else
        {
            console.WriteLine($"Unknown mission '{settings.Mission}'. Use --list to see available missions.");
            return 1;
        }

        var repository = new Repository(Repository.Find());
        var output = string.IsNullOrWhiteSpace(settings.Output)
            ? Path.Combine(
                repository.Root,
                "artifacts",
                "agent-runs",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
            )
            : Path.GetFullPath(settings.Output);

        var runner = new AgentMissionRunner(repository);
        var report = await runner
            .RunAsync(
                new AgentRunOptions
                {
                    Game = settings.Game,
                    Seed = settings.Seed,
                    OutputDirectory = output,
                    Missions = selected,
                    TimeLimitOverride = settings.TimeLimitSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
                    MaxCostOverrideUsd = settings.MaxCostUsd,
                    KeepAllRecordings = settings.KeepRecordings,
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        console.WriteLine(
            FormattableString.Invariant(
                $"Agent run finished: {report.Missions.Count} mission(s), {report.Problems.Count} unique problem(s), {report.DurationMs} ms."
            )
        );
        console.WriteLine($"Report: {Path.Combine(output, "report.md")}");
        return report.Problems.Count == 0 && report.Missions.All(static m => m.Succeeded) ? 0 : 1;
    }
}
