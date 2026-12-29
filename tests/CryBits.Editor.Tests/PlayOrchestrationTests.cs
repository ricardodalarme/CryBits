using CryBits.Content.Catalogs;
using CryBits.Content.Reading;
using CryBits.Core.Ids;
using CryBits.Core.Processes;
using CryBits.Editor.Services;
using CryBits.Editor.Services.Play;

namespace CryBits.Editor.Tests;

/// <summary>
/// The Play orchestration: one click saves, builds and starts the real server and client, and stop or a
/// crash leaves no process behind.
/// </summary>
public sealed class PlayOrchestrationTests
{
    [Fact]
    public async Task One_click_saves_builds_and_starts_the_game_on_the_open_map()
    {
        await WithStarterGameAsync(async project =>
        {
            var ct = TestContext.Current.CancellationToken;
            var opened = EditorProjects.Open(project);
            var classStart = opened.Snapshot.Definitions.Classes.All[0].StartMap;
            var maps = opened.Snapshot.Maps.All.ToArray();
            var target = maps.First(map => map.Definition.Id != classStart);
            var openMap = target.Definition.Id;
            var runner = new FakePlayProcessRunner { OnStart = FakePlayProcessRunner.ActLikeTheRealPrograms };
            using var service = new EditorPlayService(Options(), runner, new EditorPlayGameBuilder());
            var saved = false;

            var outcome = await service.StartAsync(
                new EditorPlayRequest(
                    project,
                    _ =>
                    {
                        saved = true;
                        return Task.FromResult(true);
                    },
                    openMap,
                    target.Definition.Name.Value
                ),
                ct
            );

            Assert.True(outcome.Success, string.Join('\n', service.OutputLines));
            Assert.True(saved);
            var server = runner.Find("--listen");
            var setup = runner.Find("--script");
            var client = runner.Find("--user");
            var gameFolder = ArgumentAfter(server.Spec, "--game");
            Assert.True(File.Exists(Path.Combine(gameFolder, "content.cbz")));
            Assert.Equal("7777", ArgumentAfter(server.Spec, "--port"));
            Assert.Equal("127.0.0.1:7777", ArgumentAfter(client.Spec, "--server"));
            Assert.Equal("7778", ArgumentAfter(server.Spec, "--login-port"));
            Assert.Equal("7778", ArgumentAfter(setup.Spec, "--login-port"));
            Assert.Equal("7778", ArgumentAfter(client.Spec, "--login-port"));
            Assert.Equal("editor_test", ArgumentAfter(client.Spec, "--user"));
            Assert.Equal("EditorHero", ArgumentAfter(client.Spec, "--character"));
            var script = await File.ReadAllTextAsync(ArgumentAfter(setup.Spec, "--script"), ct);
            Assert.Contains("type editor_test", script, StringComparison.Ordinal);
            Assert.Contains("type EditorHero", script, StringComparison.Ordinal);
            Assert.Contains(service.OutputLines, line =>
                line.Contains("[server] Application started", StringComparison.Ordinal)
            );
            Assert.True(service.IsActive);

            var bundle = await File.ReadAllBytesAsync(Path.Combine(gameFolder, "content.cbz"), ct);
            var read = ContentBundleSnapshotReader.Read(
                bundle,
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current)
            );
            Assert.True(read.Success);
            foreach (var definition in read.Snapshot!.Definitions.Classes.All)
            {
                Assert.Equal(openMap, definition.StartMap);
            }

            Assert.Equal(classStart, EditorProjects.Open(project).Snapshot.Definitions.Classes.All[0].StartMap);
        });
    }

    [Fact]
    public async Task Save_failure_does_not_build_or_start_anything()
    {
        var runner = new FakePlayProcessRunner();
        var builder = new FakePlayGameBuilder();
        using var service = new EditorPlayService(Options(), runner, builder);

        var outcome = await service.StartAsync(
            new EditorPlayRequest("project", _ => Task.FromResult(false)),
            TestContext.Current.CancellationToken
        );

        Assert.False(outcome.Success);
        Assert.Empty(builder.Requests);
        Assert.Empty(runner.Started);
        Assert.Contains(service.OutputLines, line =>
            line.Contains("the project could not be saved", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Build_failure_reports_problems_and_starts_nothing()
    {
        var runner = new FakePlayProcessRunner();
        var builder = new FakePlayGameBuilder
        {
            Success = false,
            Problems = ["maps/village.json: the tile index is outside the palette"],
        };
        using var service = new EditorPlayService(Options(), runner, builder);

        var outcome = await service.StartAsync(
            new EditorPlayRequest("project", _ => Task.FromResult(true)),
            TestContext.Current.CancellationToken
        );

        Assert.False(outcome.Success);
        Assert.Empty(runner.Started);
        Assert.Contains(service.OutputLines, line =>
            line.Contains("maps/village.json: the tile index is outside the palette", StringComparison.Ordinal)
        );
        Assert.False(Directory.Exists(builder.Requests.Single().SessionFolder));
    }

    [Fact]
    public async Task Stop_kills_all_started_processes_and_removes_the_session_folder()
    {
        var runner = new FakePlayProcessRunner { OnStart = FakePlayProcessRunner.ActLikeTheRealPrograms };
        var builder = new FakePlayGameBuilder();
        using var service = new EditorPlayService(Options(), runner, builder);
        Assert.True((await StartAsync(service)).Success);

        var server = runner.Find("--listen");
        var client = runner.Find("--user");
        var session = builder.Requests.Single().SessionFolder;
        Assert.True(Directory.Exists(session));

        service.Stop();

        Assert.True(server.Killed);
        Assert.True(client.Killed);
        Assert.True(server.Disposed);
        Assert.True(client.Disposed);
        Assert.False(service.IsActive);
        Assert.Equal("Stopped", service.Status);
        Assert.False(Directory.Exists(session));
    }

    [Fact]
    public async Task Dispose_kills_all_started_processes()
    {
        var runner = new FakePlayProcessRunner { OnStart = FakePlayProcessRunner.ActLikeTheRealPrograms };
        var service = new EditorPlayService(Options(), runner, new FakePlayGameBuilder());
        Assert.True((await StartAsync(service)).Success);

        var server = runner.Find("--listen");
        var client = runner.Find("--user");

        service.Dispose();

        Assert.True(server.Killed);
        Assert.True(client.Killed);
        Assert.True(server.Disposed);
        Assert.True(client.Disposed);
    }

    [Fact]
    public async Task Server_crash_stops_the_client_and_reports_the_problem()
    {
        var runner = new FakePlayProcessRunner { OnStart = FakePlayProcessRunner.ActLikeTheRealPrograms };
        var builder = new FakePlayGameBuilder();
        using var service = new EditorPlayService(Options(), runner, builder);
        Assert.True((await StartAsync(service)).Success);
        var server = runner.Find("--listen");
        var client = runner.Find("--user");
        var session = builder.Requests.Single().SessionFolder;

        server.Complete(1);

        await WaitUntilAsync(
            () => !service.IsActive && client.Killed && !Directory.Exists(session),
            TimeSpan.FromSeconds(5)
        );
        Assert.Contains(service.OutputLines, line =>
            line.Contains("The server stopped (exit code 1).", StringComparison.Ordinal)
        );
        Assert.True(client.Killed);
        Assert.False(Directory.Exists(session));
    }

    [Fact]
    public async Task Client_window_close_stops_the_server()
    {
        var runner = new FakePlayProcessRunner { OnStart = FakePlayProcessRunner.ActLikeTheRealPrograms };
        using var service = new EditorPlayService(Options(), runner, new FakePlayGameBuilder());
        Assert.True((await StartAsync(service)).Success);
        var server = runner.Find("--listen");
        var client = runner.Find("--user");

        client.Complete(0);

        await WaitUntilAsync(() => !service.IsActive && server.Killed, TimeSpan.FromSeconds(5));
        Assert.Contains(service.OutputLines, line => line.Contains("The game window closed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Setup_failure_stops_the_server_and_reports_the_problem()
    {
        var runner = new FakePlayProcessRunner
        {
            OnStart = (spec, process) =>
            {
                if (spec.Arguments.Contains("--listen"))
                {
                    process.Emit("Application started. Press Ctrl+C to shut down.");
                }
                else if (spec.Arguments.Contains("--script"))
                {
                    process.Emit("The account could not be created.", isError: true);
                    process.Complete(2);
                }
            },
        };
        using var service = new EditorPlayService(Options(), runner, new FakePlayGameBuilder());

        var outcome = await StartAsync(service);

        Assert.False(outcome.Success);
        Assert.Null(runner.FindOrDefault("--user"));
        Assert.True(runner.Find("--listen").Killed);
        Assert.Contains(service.OutputLines, line =>
            line.Contains("[setup:error] The account could not be created.", StringComparison.Ordinal)
        );
        Assert.False(service.IsActive);
    }

    [Fact]
    public async Task Build_with_missing_start_map_reports_the_problem()
    {
        await WithStarterGameAsync(async project =>
        {
            var session = Directory.CreateTempSubdirectory("crybits-play-test-").FullName;
            try
            {
                var result = await new EditorPlayGameBuilder().BuildAsync(
                    new PlayBuildRequest(
                        project,
                        session,
                        new MapId(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001")),
                        "missing map"
                    ),
                    TestContext.Current.CancellationToken
                );

                Assert.False(result.Success);
                Assert.Contains(result.Problems, problem =>
                    problem.Contains("not in the saved project", StringComparison.Ordinal)
                );
            }
            finally
            {
                Directory.Delete(session, recursive: true);
            }
        });
    }

    [Fact]
    public async Task Build_of_an_invalid_project_reports_compiler_problems()
    {
        var project = Directory.CreateTempSubdirectory("crybits-play-empty-").FullName;
        var session = Directory.CreateTempSubdirectory("crybits-play-test-").FullName;
        try
        {
            var result = await new EditorPlayGameBuilder().BuildAsync(
                new PlayBuildRequest(project, session),
                TestContext.Current.CancellationToken
            );

            Assert.False(result.Success);
            Assert.NotEmpty(result.Problems);
        }
        finally
        {
            Directory.Delete(project, recursive: true);
            Directory.Delete(session, recursive: true);
        }
    }

    private static EditorPlayOptions Options() =>
        new()
        {
            ServerProgram = "server.dll",
            ClientProgram = "client.dll",
            BuildPrograms = false,
            AllocatePort = () => 7777,
            AllocateLoginPort = () => 7778,
            ServerStartTimeout = TimeSpan.FromSeconds(5),
            ClientSetupTimeout = TimeSpan.FromSeconds(5),
        };

    private static Task<EditorPlayOutcome> StartAsync(EditorPlayService service) =>
        service.StartAsync(
            new EditorPlayRequest("project", _ => Task.FromResult(true)),
            TestContext.Current.CancellationToken
        );

    private static string ArgumentAfter(ProcessSpec spec, string name)
    {
        for (var index = 0; index + 1 < spec.Arguments.Length; index++)
        {
            if (string.Equals(spec.Arguments[index], name, StringComparison.Ordinal))
            {
                return spec.Arguments[index + 1];
            }
        }

        Assert.Fail($"The process was not started with {name}.");
        return string.Empty;
    }

    private static async Task WithStarterGameAsync(Func<string, Task> body)
    {
        var project = StarterGameCopy.Create();
        try
        {
            await body(project);
        }
        finally
        {
            try
            {
                Directory.Delete(project, recursive: true);
            }
            catch (IOException)
            {
                // A locked temporary folder is left to the system.
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                Assert.Fail("The condition was not satisfied before the timeout.");
            }

            await Task.Delay(10).ConfigureAwait(false);
        }
    }
}
