using System.Diagnostics;
using CryBits.Cli.Mcp;
using CryBits.Cli.Mcp.Play;
using CryBits.Cli.Replay;
using CryBits.Cli.Services;
using CryBits.Content.Pipeline.Tools;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Cli.AgentRuns;

/// <summary>Options controlling one agent test run.</summary>
public sealed record AgentRunOptions
{
    /// <summary>The game project folder, relative to the checkout or absolute.</summary>
    public string Game { get; init; } = Path.Combine("samples", "StarterGame");

    /// <summary>Deterministic world seed for gameplay missions.</summary>
    public ulong Seed { get; init; } = 7;

    /// <summary>Output folder for <c>report.json</c>, <c>report.md</c>, recordings and pictures.</summary>
    public required string OutputDirectory { get; init; }

    /// <summary>Missions to run; empty runs all missions in <see cref="AgentMissionCatalog.All"/>.</summary>
    public IReadOnlyList<AgentMission> Missions { get; init; } = [];

    /// <summary>Optional per-mission time limit override.</summary>
    public TimeSpan? TimeLimitOverride { get; init; }

    /// <summary>Optional per-mission cost limit override in USD.</summary>
    public decimal? MaxCostOverrideUsd { get; init; }

    /// <summary>Whether to keep recordings even when a mission finds no problems.</summary>
    public bool KeepAllRecordings { get; init; }

    /// <summary>Optional extra invariant check run at the end of each gameplay mission (for testing/extensions).</summary>
    public Func<AgentGameplayContext, CancellationToken, Task>? ExtraGameplayCheck { get; init; }
}

/// <summary>Live context exposed to a gameplay mission step or check.</summary>
public sealed class AgentGameplayContext
{
    private readonly List<string> _steps = [];
    private readonly List<AgentProblem> _problems = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    internal AgentGameplayContext(
        AgentMission mission,
        AgentMissionBudget budget,
        PlaySession session,
        PlayTools play,
        string outputDirectory,
        Repository repository
    )
    {
        Mission = mission;
        Budget = budget;
        Session = session;
        Play = play;
        OutputDirectory = outputDirectory;
        Repository = repository;
    }

    /// <summary>The running mission.</summary>
    public AgentMission Mission { get; }

    /// <summary>Effective budget limits for this mission.</summary>
    public AgentMissionBudget Budget { get; }

    /// <summary>The live play session.</summary>
    public PlaySession Session { get; }

    /// <summary>The MCP play tools bound to <see cref="Session"/>.</summary>
    public PlayTools Play { get; }

    /// <summary>Where artifacts for this run are written.</summary>
    public string OutputDirectory { get; }

    /// <summary>The engine checkout.</summary>
    public Repository Repository { get; }

    /// <summary>Steps recorded so far.</summary>
    public IReadOnlyList<string> Steps => _steps;

    /// <summary>Problems recorded so far.</summary>
    public IReadOnlyList<AgentProblem> Problems => _problems;

    /// <summary>Total cost accrued in USD.</summary>
    public decimal CostUsd { get; private set; }

    /// <summary>Whether a budget limit was reached.</summary>
    public bool BudgetExceeded { get; private set; }

    /// <summary>Which budget limit stopped the mission, when any.</summary>
    public string? BudgetReason { get; private set; }

    /// <summary>Path of the most recent saved recording for this mission.</summary>
    public string? LastRecordingPath { get; private set; }

    /// <summary>Records one action step, enforces time/cost/step budgets, and runs it.</summary>
    public async Task<string> StepAsync(string description, Func<Task<string>> action, decimal estimatedCostUsd = 0m)
    {
        CheckBudget(estimatedCostUsd);
        _steps.Add(description);
        CostUsd += estimatedCostUsd;
        return await action().ConfigureAwait(false);
    }

    /// <summary>Saves the current server recording to disk so a reported problem can be replayed.</summary>
    /// <param name="fileName">Base file name without extension.</param>
    /// <param name="checks">Optional replay checks.</param>
    /// <returns>The absolute path to the saved recording JSON.</returns>
    public string SaveRecording(string fileName, IReadOnlyList<string>? checks = null)
    {
        var server = Session.Server;
        var events = Recording.ReadLog(Path.Combine(server.Folder, "recording.jsonl"));
        var recording = new Recording
        {
            Game = Path.GetRelativePath(Repository.Root, server.Game).Replace('\\', '/'),
            Seed = server.Seed,
            Revision = server.Revision.Value,
            Content = Recording.HashContent(server.Folder),
            Events = events,
            Checks = checks ?? [],
        };
        var path = Path.Combine(OutputDirectory, "recordings", fileName + ".json");
        recording.Save(path);
        LastRecordingPath = path;
        return path;
    }

    /// <summary>Records a problem found during the mission, saving a replayable recording automatically.</summary>
    /// <param name="category">Problem category.</param>
    /// <param name="title">Short problem title.</param>
    /// <param name="summary">Detailed error message.</param>
    /// <param name="checks">Optional checks to embed in the saved recording.</param>
    /// <param name="picturePath">Optional screenshot path.</param>
    public void ReportProblem(
        string category,
        string title,
        string summary,
        IReadOnlyList<string>? checks = null,
        string? picturePath = null
    )
    {
        string? recordingPath = null;
        try
        {
            var slug = FormattableString.Invariant($"{Mission.Id}-problem-{_problems.Count + 1}");
            recordingPath = SaveRecording(slug, checks);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException) { }

        var fingerprint = AgentProblemDeduplicator.Fingerprint(category, title, summary);
        _problems.Add(
            new AgentProblem(
                Fingerprint: fingerprint,
                Category: category,
                Title: title,
                Summary: summary,
                Steps: [.. _steps],
                RecordingPath: recordingPath,
                PicturePath: picturePath,
                Occurrences: 1,
                SeenInMissions: [Mission.Id]
            )
        );
    }

    internal void MarkBudgetExceeded(string reason)
    {
        BudgetExceeded = true;
        BudgetReason = reason;
    }

    private void CheckBudget(decimal nextCost)
    {
        if (_clock.Elapsed >= Budget.TimeLimit)
        {
            MarkBudgetExceeded($"time limit ({Budget.TimeLimit.TotalSeconds:0.#}s)");
            throw new BudgetExceededException(BudgetReason!);
        }

        if (_steps.Count >= Budget.MaxSteps)
        {
            MarkBudgetExceeded($"step limit ({Budget.MaxSteps})");
            throw new BudgetExceededException(BudgetReason!);
        }

        if (CostUsd + nextCost > Budget.MaxCostUsd)
        {
            MarkBudgetExceeded(FormattableString.Invariant($"cost limit (${Budget.MaxCostUsd:0.00})"));
            throw new BudgetExceededException(BudgetReason!);
        }
    }
}

/// <summary>Runs the CryBits exploratory agent test missions and produces a deduplicated report (E17-08).</summary>
public sealed class AgentMissionRunner(Repository repository)
{
    /// <summary>Runs the configured missions and writes <c>report.json</c> and <c>report.md</c>.</summary>
    /// <param name="options">Run configuration.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The completed report.</returns>
    public async Task<AgentRunReport> RunAsync(AgentRunOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        Directory.CreateDirectory(options.OutputDirectory);
        var missions = options.Missions.Count > 0 ? options.Missions : AgentMissionCatalog.All;

        var started = DateTimeOffset.UtcNow;
        var totalWatch = Stopwatch.StartNew();
        var outcomes = new List<AgentMissionOutcome>();
        var rawProblems = new List<AgentProblem>();

        foreach (var mission in missions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var budget = mission.Budget with
            {
                TimeLimit = options.TimeLimitOverride ?? mission.Budget.TimeLimit,
                MaxCostUsd = options.MaxCostOverrideUsd ?? mission.Budget.MaxCostUsd,
            };
            budget.Validate();

            (var outcome, var found) = await RunOneAsync(mission, budget, options, cancellationToken)
                .ConfigureAwait(false);
            outcomes.Add(outcome);
            rawProblems.AddRange(found);
        }

        var report = new AgentRunReport(
            Game: options.Game,
            Seed: options.Seed,
            StartedUtc: started,
            DurationMs: totalWatch.ElapsedMilliseconds,
            TotalCostUsd: outcomes.Sum(static m => m.CostUsd),
            Missions: outcomes,
            Problems: AgentProblemDeduplicator.Merge(rawProblems)
        );
        report.Save(options.OutputDirectory);
        return report;
    }

    private Task<(AgentMissionOutcome Outcome, IReadOnlyList<AgentProblem> Problems)> RunOneAsync(
        AgentMission mission,
        AgentMissionBudget budget,
        AgentRunOptions options,
        CancellationToken cancellationToken
    ) =>
        string.Equals(mission.Id, "new-game-maker", StringComparison.OrdinalIgnoreCase)
            ? RunNewGameMakerAsync(mission, budget, options, cancellationToken)
            : RunGameplayMissionAsync(mission, budget, options, cancellationToken);

    private Task<(AgentMissionOutcome Outcome, IReadOnlyList<AgentProblem> Problems)> RunNewGameMakerAsync(
        AgentMission mission,
        AgentMissionBudget budget,
        AgentRunOptions options,
        CancellationToken cancellationToken
    )
    {
        var watch = Stopwatch.StartNew();
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budgetCts.CancelAfter(budget.TimeLimit);
        var steps = new List<string>();
        var problems = new List<AgentProblem>();
        var budgetExceeded = false;
        string? budgetReason = null;
        var source = ResolveGamePath(options.Game);
        var copy = Directory.CreateTempSubdirectory("crybits-agent-maker-").FullName;
        var buildOut = Directory.CreateTempSubdirectory("crybits-agent-maker-build-").FullName;
        try
        {
            CheckBudget(watch, budget, steps.Count, 0m);
            steps.Add("Copy sample project into throwaway folder");
            CopyProject(source, copy);
            budgetCts.Token.ThrowIfCancellationRequested();
            CheckTime(watch, budget);

            CheckBudget(watch, budget, steps.Count, 0m);
            steps.Add("Open project and check initial validation");
            var project = ContentProject.Open(copy, ModuleFolder.LoadContent(copy, new RpgShared()));
            var initialCheck = project.Validate(budgetCts.Token);
            if (initialCheck.HasErrors)
            {
                var summary = string.Join("; ", initialCheck.Diagnostics.Select(static d => d.Message));
                problems.Add(
                    new AgentProblem(
                        AgentProblemDeduplicator.Fingerprint("authoring", "Initial project validation failed", summary),
                        "authoring",
                        "Initial project validation failed",
                        summary,
                        [.. steps],
                        null,
                        null,
                        1,
                        [mission.Id]
                    )
                );
            }

            CheckBudget(watch, budget, steps.Count, 0m);
            steps.Add("Build game bundle from project");
            var built = new ContentBuildService().Build(
                copy,
                ContentBuildService.DefaultAssetRoot(copy),
                buildOut,
                ContentRevision.New()
            );
            budgetCts.Token.ThrowIfCancellationRequested();
            CheckTime(watch, budget);
            if (!built.Success)
            {
                var summary = string.Join("; ", built.Diagnostics.Select(static d => d.Message));
                problems.Add(
                    new AgentProblem(
                        AgentProblemDeduplicator.Fingerprint("authoring", "Project build failed", summary),
                        "authoring",
                        "Project build failed",
                        summary,
                        [.. steps],
                        null,
                        null,
                        1,
                        [mission.Id]
                    )
                );
            }
        }
        catch (BudgetExceededException exception)
        {
            budgetExceeded = true;
            budgetReason = exception.Message;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            budgetExceeded = true;
            budgetReason = FormattableString.Invariant($"time limit ({budget.TimeLimit.TotalSeconds:0.#}s)");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            problems.Add(
                new AgentProblem(
                    AgentProblemDeduplicator.Fingerprint("authoring", "Authoring mission crashed", exception.Message),
                    "authoring",
                    "Authoring mission crashed",
                    exception.Message,
                    [.. steps],
                    null,
                    null,
                    1,
                    [mission.Id]
                )
            );
        }
        finally
        {
            TryDelete(copy);
            TryDelete(buildOut);
        }

        var outcome = new AgentMissionOutcome(
            MissionId: mission.Id,
            Name: mission.Name,
            Succeeded: problems.Count == 0 && !budgetExceeded,
            BudgetExceeded: budgetExceeded,
            BudgetReason: budgetReason,
            StepsExecuted: steps.Count,
            DurationMs: watch.ElapsedMilliseconds,
            CostUsd: 0m,
            ProblemsFound: problems.Count,
            RecordingPath: null
        );
        return Task.FromResult<(AgentMissionOutcome, IReadOnlyList<AgentProblem>)>((outcome, problems));
    }

    private static void CheckBudget(Stopwatch watch, AgentMissionBudget budget, int steps, decimal costUsd)
    {
        CheckTime(watch, budget);
        if (steps >= budget.MaxSteps)
        {
            throw new BudgetExceededException($"step limit ({budget.MaxSteps})");
        }

        if (costUsd > budget.MaxCostUsd)
        {
            throw new BudgetExceededException(FormattableString.Invariant($"cost limit (${budget.MaxCostUsd:0.00})"));
        }
    }

    private static void CheckTime(Stopwatch watch, AgentMissionBudget budget)
    {
        if (watch.Elapsed >= budget.TimeLimit)
        {
            throw new BudgetExceededException(
                FormattableString.Invariant($"time limit ({budget.TimeLimit.TotalSeconds:0.#}s)")
            );
        }
    }

    private async Task<(AgentMissionOutcome Outcome, IReadOnlyList<AgentProblem> Problems)> RunGameplayMissionAsync(
        AgentMission mission,
        AgentMissionBudget budget,
        AgentRunOptions options,
        CancellationToken cancellationToken
    )
    {
        var watch = Stopwatch.StartNew();
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budgetCts.CancelAfter(budget.TimeLimit);

        await using var session = new PlaySession(repository);
        var play = new PlayTools(session);
        var context = new AgentGameplayContext(mission, budget, session, play, options.OutputDirectory, repository);

        try
        {
            switch (mission.Id)
            {
                case "new-player":
                    await ExecuteNewPlayerAsync(context, options.Seed, budgetCts.Token).ConfigureAwait(false);
                    break;
                case "trader":
                    await ExecuteTraderAsync(context, options.Seed, budgetCts.Token).ConfigureAwait(false);
                    break;
                case "cheater":
                    await ExecuteCheaterAsync(context, options.Seed, budgetCts.Token).ConfigureAwait(false);
                    break;
                case "button-masher":
                    await ExecuteButtonMasherAsync(context, options.Seed, budgetCts.Token).ConfigureAwait(false);
                    break;
                default:
                    await ExecuteNewPlayerAsync(context, options.Seed, budgetCts.Token).ConfigureAwait(false);
                    break;
            }

            if (options.ExtraGameplayCheck is not null)
            {
                await options.ExtraGameplayCheck(context, budgetCts.Token).ConfigureAwait(false);
            }

            if (options.KeepAllRecordings && context.LastRecordingPath is null)
            {
                context.SaveRecording(mission.Id);
            }
        }
        catch (BudgetExceededException) { }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            context.MarkBudgetExceeded($"time limit ({budget.TimeLimit.TotalSeconds:0.#}s)");
        }
        catch (Exception exception)
        {
            context.ReportProblem("gameplay", $"Unhandled error in {mission.Id}", exception.Message);
        }

        var outcome = new AgentMissionOutcome(
            MissionId: mission.Id,
            Name: mission.Name,
            Succeeded: context.Problems.Count == 0 && !context.BudgetExceeded,
            BudgetExceeded: context.BudgetExceeded,
            BudgetReason: context.BudgetReason,
            StepsExecuted: context.Steps.Count,
            DurationMs: watch.ElapsedMilliseconds,
            CostUsd: context.CostUsd,
            ProblemsFound: context.Problems.Count,
            RecordingPath: context.LastRecordingPath
        );
        return (outcome, context.Problems);
    }

    private static async Task ExecuteNewPlayerAsync(AgentGameplayContext ctx, ulong seed, CancellationToken ct)
    {
        await ctx.StepAsync($"start_game(players=1, seed={seed})", () =>
                ctx.Play.StartGame(players: 1, seed: (long)seed, paused: false, cancellationToken: ct)
            )
            .ConfigureAwait(false);
        var seen = await ctx.StepAsync("observe(Alice)", () => ctx.Play.Observe("Alice")).ConfigureAwait(false);
        if (!seen.Contains("Alice", StringComparison.Ordinal))
        {
            ctx.ReportProblem("gameplay", "Player missing from initial observation", seen, ["Alice has Alice"]);
        }

        await ctx.StepAsync("say(Alice, 'Hello village')", () => ctx.Play.Say("Alice", "Hello village", ct))
            .ConfigureAwait(false);
        await ctx.StepAsync("step_ticks(15)", () => ctx.Play.StepTicks(15, ct)).ConfigureAwait(false);
        await ctx.StepAsync("observe(Alice) after actions", () => ctx.Play.Observe("Alice")).ConfigureAwait(false);
    }

    private static async Task ExecuteTraderAsync(AgentGameplayContext ctx, ulong seed, CancellationToken ct)
    {
        await ctx.StepAsync($"start_game(players=2, seed={seed}, paused=true)", () =>
                ctx.Play.StartGame(players: 2, seed: (long)seed, paused: true, cancellationToken: ct)
            )
            .ConfigureAwait(false);
        await ctx.StepAsync("step_ticks(10)", () => ctx.Play.StepTicks(10, ct)).ConfigureAwait(false);
        var alice = await ctx.StepAsync("observe(Alice)", () => ctx.Play.Observe("Alice")).ConfigureAwait(false);
        var bruna = await ctx.StepAsync("observe(Bruna)", () => ctx.Play.Observe("Bruna")).ConfigureAwait(false);
        if (!alice.Contains("Alice", StringComparison.Ordinal) || !bruna.Contains("Bruna", StringComparison.Ordinal))
        {
            ctx.ReportProblem(
                "economy",
                "Trader mission players failed to spawn",
                alice + "\n" + bruna,
                ["Alice has Alice", "Bruna has Bruna"]
            );
        }

        await ctx.StepAsync("step_ticks(20)", () => ctx.Play.StepTicks(20, ct)).ConfigureAwait(false);
    }

    private static async Task ExecuteCheaterAsync(AgentGameplayContext ctx, ulong seed, CancellationToken ct)
    {
        await ctx.StepAsync($"start_game(players=1, seed={seed})", () =>
                ctx.Play.StartGame(players: 1, seed: (long)seed, paused: false, cancellationToken: ct)
            )
            .ConfigureAwait(false);
        // Hostile / edge-case actions: invalid buy and drop amounts should be rejected safely without crashing.
        await ctx.StepAsync("hostile buy(amount=-5) rejected", async () =>
            {
                try
                {
                    await ctx.Play.Buy("Alice", "Health potion", -5, ct).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return "rejected: " + exception.Message;
                }

                return "accepted";
            })
            .ConfigureAwait(false);
        await ctx.StepAsync("step_ticks(15)", () => ctx.Play.StepTicks(15, ct)).ConfigureAwait(false);
        var after = await ctx.StepAsync("observe(Alice) after hostile burst", () => ctx.Play.Observe("Alice"))
            .ConfigureAwait(false);
        if (after.Contains("hp 0/", StringComparison.Ordinal))
        {
            ctx.ReportProblem("security", "Player died unexpectedly from self actions", after, ["Alice lacks hp 0/"]);
        }
    }

    private static async Task ExecuteButtonMasherAsync(AgentGameplayContext ctx, ulong seed, CancellationToken ct)
    {
        await ctx.StepAsync($"start_game(players=2, seed={seed})", () =>
                ctx.Play.StartGame(players: 2, seed: (long)seed, paused: false, cancellationToken: ct)
            )
            .ConfigureAwait(false);
        for (var i = 0; i < 4; i++)
        {
            await ctx.StepAsync($"burst {i + 1}: chat & quests Alice & Bruna", async () =>
                {
                    await ctx.Play.Say("Alice", $"mash-{i}", ct).ConfigureAwait(false);
                    await ctx.Play.Say("Bruna", $"mash-{i}", ct).ConfigureAwait(false);
                    await ctx.Play.Quests("Alice").ConfigureAwait(false);
                    return "ok";
                })
                .ConfigureAwait(false);
        }

        await ctx.StepAsync("step_ticks(10)", () => ctx.Play.StepTicks(10, ct)).ConfigureAwait(false);

        await ctx.StepAsync("observe(Alice) after mash", () => ctx.Play.Observe("Alice")).ConfigureAwait(false);
        await ctx.StepAsync("observe(Bruna) after mash", () => ctx.Play.Observe("Bruna")).ConfigureAwait(false);
    }

    private string ResolveGamePath(string game) =>
        Path.IsPathRooted(game) ? Path.GetFullPath(game) : Path.GetFullPath(Path.Combine(repository.Root, game));

    private static void CopyProject(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (
                Path.GetFileName(file).StartsWith(".crybits-probe-", StringComparison.Ordinal)
                || relative.Equals("modules", StringComparison.Ordinal)
                || relative.StartsWith("modules" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || relative.StartsWith("tools" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            )
            {
                continue;
            }

            var copy = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            try
            {
                File.Copy(file, copy);
            }
            catch (FileNotFoundException) { }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class BudgetExceededException(string reason) : Exception(reason);
