using System.ComponentModel;
using System.Text.RegularExpressions;
using CryBits.Cli.Mcp.Play;
using CryBits.Server.Operations;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace CryBits.Cli.Mcp.Replay;

/// <summary>Keeps what happened in the running game, plays it again and turns it into a test.</summary>
[McpServerToolType]
public sealed partial class RecordingTools(PlaySession game, Repository repository)
{
    private const string Checks =
        "What must be true at the end, each 'Name has text' or 'Name lacks text', matched against that player's observe.";

    [
        McpServerTool(Name = "save_recording"),
        Description(
            "Save what happened since start_game (or set_seed) as a recording that replay can play again. A game played in real windows is recorded too."
        )
    ]
    public Task<string> Save(
        [Description("A short name: letters, digits and dashes")] string name,
        [Description(Checks)] string[]? checks = null
    ) =>
        Run(() =>
        {
            var path = Place(Path.Combine("artifacts", "play", "recordings"), name);
            var recording = Capture(checks);
            recording.Save(path);
            return Task.FromResult($"saved {path}: {Describe(recording)}");
        });

    [
        McpServerTool(Name = "replay"),
        Description(
            "Play a saved recording again on a fresh server, tick by tick: says whether the state came out the same and which checks hold. The running game is not touched."
        )
    ]
    public Task<string> Replay(
        [Description("The name given to save_recording or make_test")] string name,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var result = await Replayer
                .RunAsync(repository, Recording.Load(Existing(name)), cancellationToken)
                .ConfigureAwait(false);
            return result.ToString();
        });

    [
        McpServerTool(Name = "make_test"),
        Description(
            "Turn the running game, or a saved recording, into a test of this checkout. Give checks that state the CORRECT behaviour: with the bug still there the new test fails, and it passes once the bug is fixed."
        )
    ]
    public Task<string> MakeTest(
        [Description("A short name that says what goes wrong: letters, digits and dashes")] string name,
        [Description(Checks)] string[] checks,
        [Description("A saved recording to start from, instead of the running game")] string from = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            if (checks.Length == 0)
            {
                throw new InvalidOperationException("A test needs at least one check.");
            }

            foreach (var check in checks)
            {
                Replayer.Parse(check);
            }

            var recording = from.Length > 0 ? Recording.Load(Existing(from)) with { Checks = checks } : Capture(checks);
            var result = await Replayer.RunAsync(repository, recording, cancellationToken).ConfigureAwait(false);
            var path = Place(TestsFolder, name);
            recording.Save(path);
            var now =
                result.FailedChecks.Count == 0
                    ? "It PASSES now: if the bug is still there, the checks do not catch it."
                    : "It fails now, as a test of an open bug should.";
            return $"wrote {path}: {Describe(recording)}\n{now}\n{result}\nRun it with: dotnet test tests/CryBits.Cli.Tests";
        });

    /// <summary>
    /// Where <c>make_test</c> writes, from the checkout. The tests run every recording they find here.
    /// </summary>
    public static readonly string TestsFolder = Path.Combine("tests", "CryBits.Cli.Tests", "Recordings");

    private Recording Capture(string[]? checks)
    {
        var server = game.Server;
        var events = Recording.ReadLog(Path.Combine(server.Folder, "recording.jsonl"));
        if (!events.OfType<RecordedJoin>().Any())
        {
            throw new InvalidOperationException("Nothing to save: no player has entered the game yet.");
        }

        foreach (var check in checks ?? [])
        {
            Replayer.Parse(check);
        }

        return new Recording
        {
            Game = Path.GetRelativePath(repository.Root, server.Game).Replace('\\', '/'),
            Seed = server.Seed,
            Revision = server.Revision.Value,
            Content = Recording.HashContent(server.Folder),
            Events = events,
            Checks = checks ?? [],
        };
    }

    private static string Describe(Recording recording) =>
        $"{recording.Events.OfType<RecordedJoin>().Count()} join(s), {recording.Events.OfType<RecordedCommand>().Count()} command(s), "
        + $"up to tick {recording.Events[^1].Tick}";

    private string Place(string folder, string name) =>
        SafeName().IsMatch(name)
            ? Path.Combine(repository.Root, folder, name + ".json")
            : throw new InvalidOperationException("A name is letters, digits and dashes.");

    private string Existing(string name)
    {
        var saved = Place(Path.Combine("artifacts", "play", "recordings"), name);
        var test = Place(TestsFolder, name);
        return File.Exists(saved) ? saved
            : File.Exists(test) ? test
            : throw new InvalidOperationException($"No recording '{name}'.");
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{0,60}$")]
    private static partial Regex SafeName();

    // The SDK hides exception text from the client unless it is an McpException, and the agent needs it.
    private static async Task<T> Run<T>(Func<Task<T>> tool)
    {
        try
        {
            return await tool().ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception
                    is InvalidOperationException
                        or IOException
                        or InvalidDataException
                        or System.Text.Json.JsonException
            )
        {
            throw new McpException(exception.Message);
        }
    }
}
