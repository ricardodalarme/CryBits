using CryBits.Cli.Mcp;
using CryBits.Cli.Replay;
using CryBits.Server.Operations;

namespace CryBits.Cli.Tests;

/// <summary>A game played through the tools is recorded and played again, hash for hash.</summary>
public sealed class RecordingTests
{
    [Fact]
    public async Task A_recorded_game_replays_with_the_same_state()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var repository = new Repository(Repository.Find());
        await using var game = new PlaySession(repository);
        var play = new PlayTools(game);
        await play.StartGame(players: 2, seed: 7, cancellationToken: ct);
        await play.Move("Alice", x: 24, y: 14, cancellationToken: ct);
        await play.Say("Bruna", "over here", ct);
        await play.Buy("Alice", "potion", cancellationToken: ct);
        await play.Drop("Alice", "potion", cancellationToken: ct);
        await play.PickUp("Alice", cancellationToken: ct);
        await play.Leave("Bruna");
        await play.Move("Alice", x: 22, y: 14, cancellationToken: ct);
        await play.Rejoin("Bruna", ct);
        await play.Move("Bruna", x: 23, y: 14, cancellationToken: ct);
        await play.StepTicks(5, ct);

        var tools = new RecordingTools(game, repository);
        string saved = await tools.Save("replay-test", ["Alice has Alice at", "Alice lacks no such text"]);
        string path = Path.Combine(repository.Root, "artifacts", "play", "recordings", "replay-test.json");
        Recording recording = Recording.Load(path);
        ReplayResult result = await Replayer.RunAsync(repository, recording, ct);

        Assert.True(recording.Events.OfType<RecordedJoin>().Count() == 3, saved);
        Assert.NotEmpty(recording.Events.OfType<RecordedLeave>());
        Assert.Null(result.DivergedAt);
        Assert.False(result.ContentChanged);
        Assert.True(result.HashesCompared > 10, result.ToString());
        Assert.Empty(result.FailedChecks);

        ReplayResult broken = await Replayer.RunAsync(
            repository,
            recording with { Checks = ["Alice has a golden crown"] },
            ct);
        Assert.Single(broken.FailedChecks);

        // Days are inputs: a replay takes them from the recording, a change in the middle included.
        var days = recording.Events.OfType<RecordedDay>().ToList();
        Assert.Single(days);
        long later = recording.Events[recording.Events.Count / 2].Tick;
        ReplayResult nextDay = await Replayer.RunAsync(
            repository,
            recording with
            {
                Events = [.. recording.Events.Append(new RecordedDay(later, days[0].Day + 1)).OrderBy(static e => e.Tick)],
            },
            ct);
        Assert.Null(nextDay.DivergedAt);

        // The comparison is not vacuous: another seed is another game.
        ReplayResult other = await Replayer.RunAsync(repository, recording with { Seed = 8 }, ct);
        Assert.NotNull(other.DivergedAt);
    }
}
