using CryBits.Cli.Mcp;
using CryBits.Cli.Mcp.Play;
using CryBits.Cli.Replay;

namespace CryBits.Cli.Tests;

/// <summary>
/// Bugs found by playing. Each file in <c>Recordings</c> is a recorded game with checks that state what should
/// happen; <c>make_test</c> writes them. The state hashes are not compared here, because a fix changes them.
/// </summary>
public sealed class RecordingCorpusTests
{
    private static string Folder => Path.Combine(Repository.Find(), RecordingTools.TestsFolder);

    public static TheoryData<string> Names =>
        [
            .. Directory
                .EnumerateFiles(Folder, "*.json")
                .Select(static path => Path.GetFileName(path))
                .Order(StringComparer.Ordinal),
        ];

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Recorded_bug_stays_fixed(string name)
    {
        var result = await Replayer.RunAsync(
            new Repository(Repository.Find()),
            Recording.Load(Path.Combine(Folder, name)),
            TestContext.Current.CancellationToken
        );

        Assert.True(result.FailedChecks.Count == 0, string.Join('\n', result.FailedChecks));
    }
}
