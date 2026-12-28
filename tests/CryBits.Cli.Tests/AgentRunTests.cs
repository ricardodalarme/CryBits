using CryBits.Cli.AgentRuns;
using CryBits.Cli.Mcp;
using CryBits.Cli.Replay;

namespace CryBits.Cli.Tests;

/// <summary>Scheduled exploratory agent test runs, budgets, deduplication and replayable reports (E17-08).</summary>
public sealed class AgentRunTests
{
    // These tests run a real game, so a wall-clock budget would make their result depend on how busy the
    // machine is. Only the limit under test may stop a mission.
    private static readonly TimeSpan NoTimeLimit = TimeSpan.FromHours(1);

    [Fact]
    public void Catalog_defines_all_five_missions_with_valid_time_and_cost_limits()
    {
        string[] expected = ["new-game-maker", "new-player", "trader", "cheater", "button-masher"];
        Assert.Equal(expected, AgentMissionCatalog.All.Select(static m => m.Id));
        foreach (var mission in AgentMissionCatalog.All)
        {
            mission.Budget.Validate();
            Assert.True(mission.Budget.TimeLimit > TimeSpan.Zero);
            Assert.True(mission.Budget.MaxCostUsd > 0m);
            Assert.False(string.IsNullOrWhiteSpace(mission.Prompt));
        }
    }

    [Fact]
    public void Deduplicator_merges_duplicate_problems_across_missions_keeping_shortest_steps_and_artifacts()
    {
        var first = new AgentProblem(
            Fingerprint: string.Empty,
            Category: "gameplay",
            Title: "Unexpected disconnect",
            Summary: "Entity 0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b dropped at tick 42",
            Steps: ["start_game", "walk east", "attack", "step_ticks(20)"],
            RecordingPath: "/tmp/rec-1.json",
            PicturePath: null,
            Occurrences: 1,
            SeenInMissions: ["new-player"]
        );
        var second = new AgentProblem(
            Fingerprint: string.Empty,
            Category: "gameplay",
            Title: "Unexpected disconnect",
            Summary: "Entity 0198f2d4-0000-7000-8000-00000000dead dropped at tick 99",
            Steps: ["start_game", "attack"],
            RecordingPath: "/tmp/rec-2.json",
            PicturePath: "/tmp/pic-2.png",
            Occurrences: 1,
            SeenInMissions: ["button-masher"]
        );

        var merged = AgentProblemDeduplicator.Merge([first, second]);
        var single = Assert.Single(merged);
        Assert.Equal(2, single.Occurrences);
        Assert.Equal(["button-masher", "new-player"], single.SeenInMissions);
        Assert.Equal(["start_game", "attack"], single.Steps);
        Assert.Equal("/tmp/rec-1.json", single.RecordingPath);
        Assert.Equal("/tmp/pic-2.png", single.PicturePath);
    }

    [Fact]
    public async Task Sample_run_produces_report_whose_problems_can_be_repeated_from_their_recordings()
    {
        var output = Directory.CreateTempSubdirectory("crybits-agent-run-").FullName;
        try
        {
            var repository = new Repository(ContentTestClient.FindRoot());
            var runner = new AgentMissionRunner(repository);
            var ct = TestContext.Current.CancellationToken;

            var report = await runner.RunAsync(
                new AgentRunOptions
                {
                    Game = Path.Combine("samples", "StarterGame"),
                    Seed = 7,
                    OutputDirectory = output,
                    TimeLimitOverride = NoTimeLimit,
                    Missions =
                    [
                        AgentMissionCatalog.Find("new-game-maker")!,
                        AgentMissionCatalog.Find("new-player")!,
                        AgentMissionCatalog.Find("cheater")!,
                    ],
                    ExtraGameplayCheck = (ctx, _) =>
                    {
                        // Simulate a bug hit by both gameplay missions so deduplication and replay are both proved.
                        ctx.ReportProblem(
                            category: "gameplay",
                            title: "Simulated invariant regression",
                            summary: $"Observed Alice at tick {ctx.Steps.Count} when invariant expected absence",
                            checks: ["Alice lacks Alice"],
                            picturePath: Path.Combine(output, "picture.png")
                        );
                        return Task.CompletedTask;
                    },
                },
                ct
            );

            Assert.Equal(3, report.Missions.Count);
            Assert.True(report.Missions.Single(static m => m.MissionId == "new-game-maker").Succeeded);
            Assert.True(File.Exists(Path.Combine(output, "report.json")));
            Assert.True(File.Exists(Path.Combine(output, "report.md")));

            var problem = Assert.Single(report.Problems);
            Assert.Equal(2, problem.Occurrences);
            Assert.Equal(["cheater", "new-player"], problem.SeenInMissions);
            Assert.NotEmpty(problem.Steps);
            Assert.NotNull(problem.RecordingPath);
            Assert.True(File.Exists(problem.RecordingPath));

            // The reported problem can be repeated deterministically from its saved recording.
            var recording = Recording.Load(problem.RecordingPath!);
            var replay = await Replayer.RunAsync(repository, recording, ct);
            Assert.Null(replay.DivergedAt);
            Assert.True(replay.HashesCompared > 0);
            Assert.NotEmpty(replay.FailedChecks);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task New_game_maker_mission_stops_when_step_budget_is_exceeded()
    {
        var output = Directory.CreateTempSubdirectory("crybits-agent-maker-budget-").FullName;
        try
        {
            var repository = new Repository(ContentTestClient.FindRoot());
            var runner = new AgentMissionRunner(repository);
            var tiny = AgentMissionCatalog.Find("new-game-maker")! with
            {
                Budget = new AgentMissionBudget(NoTimeLimit, 0.75m, MaxSteps: 1),
            };

            var report = await runner.RunAsync(
                new AgentRunOptions
                {
                    Game = Path.Combine("samples", "StarterGame"),
                    Seed = 7,
                    OutputDirectory = output,
                    Missions = [tiny],
                },
                TestContext.Current.CancellationToken
            );

            var outcome = Assert.Single(report.Missions);
            Assert.True(outcome.BudgetExceeded);
            Assert.Contains("step limit", outcome.BudgetReason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, outcome.StepsExecuted);
            Assert.False(outcome.Succeeded);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task Mission_stops_cleanly_when_step_budget_is_exceeded()
    {
        var output = Directory.CreateTempSubdirectory("crybits-agent-budget-").FullName;
        try
        {
            var repository = new Repository(ContentTestClient.FindRoot());
            var runner = new AgentMissionRunner(repository);
            var tiny = AgentMissionCatalog.Find("new-player")! with
            {
                Budget = new AgentMissionBudget(NoTimeLimit, 0.10m, MaxSteps: 1),
            };

            var report = await runner.RunAsync(
                new AgentRunOptions
                {
                    Game = Path.Combine("samples", "StarterGame"),
                    Seed = 7,
                    OutputDirectory = output,
                    Missions = [tiny],
                },
                TestContext.Current.CancellationToken
            );

            var outcome = Assert.Single(report.Missions);
            Assert.True(outcome.BudgetExceeded);
            Assert.Contains("step limit", outcome.BudgetReason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, outcome.StepsExecuted);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }
}
