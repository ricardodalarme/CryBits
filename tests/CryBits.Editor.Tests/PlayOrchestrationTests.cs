using CryBits.Editor.Services;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Reading;
using CryBits.Core.Ids;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Services.Play;
using Xunit;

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
            CancellationToken ct = TestContext.Current.CancellationToken;
            ProjectFolder opened = EditorProjects.Open(project);
            MapId classStart = opened.Snapshot.Definitions.Classes.All[0].StartMap;
            MapContent[] maps = opened.Snapshot.Maps.All.ToArray();
            MapContent target = maps.First(map => map.Definition.Id != classStart);
            MapId openMap = target.Definition.Id;
            var runner = new FakePlayProcessRunner();
            runner.OnStart = runner.ActLikeTheRealPrograms;
            using var service = new EditorPlayService(Options(), runner, new EditorPlayGameBuilder());
            var saved = false;

            EditorPlayOutcome outcome = await service.StartAsync(
                new EditorPlayRequest(
                    project,
                    _ =>
                    {
                        saved = true;
                        return Task.FromResult(true);
                    },
                    openMap,
                    target.Definition.Name.Value),
                ct);

            Assert.True(outcome.Success, string.Join('\n', service.OutputLines));
            Assert.True(saved);
            FakePlayProcess server = runner.Find("--listen");
            FakePlayProcess setup = runner.Find("--script");
            FakePlayProcess client = runner.Find("--user");
            string gameFolder = ArgumentAfter(server.Spec, "--game");
            Assert.True(File.Exists(Path.Combine(gameFolder, "content.cbz")));
            Assert.Equal("7777", ArgumentAfter(server.Spec, "--port"));
            Assert.Equal("127.0.0.1:7777", ArgumentAfter(client.Spec, "--server"));
            Assert.Equal("7778", ArgumentAfter(server.Spec, "--login-port"));
            Assert.Equal("7778", ArgumentAfter(setup.Spec, "--login-port"));
            Assert.Equal("7778", ArgumentAfter(client.Spec, "--login-port"));
            Assert.Equal("editor_test", ArgumentAfter(client.Spec, "--user"));
            Assert.Equal("EditorHero", ArgumentAfter(client.Spec, "--character"));
            string script = await File.ReadAllTextAsync(ArgumentAfter(setup.Spec, "--script"), ct);
            Assert.Contains("type editor_test", script, StringComparison.Ordinal);
            Assert.Contains("type EditorHero", script, StringComparison.Ordinal);
            Assert.Contains(
                service.OutputLines,
                line => line.Contains("[server] Application started", StringComparison.Ordinal));
            Assert.True(service.IsActive);

            byte[] bundle = await File.ReadAllBytesAsync(Path.Combine(gameFolder, "content.cbz"), ct);
            ContentSnapshotReadResult read = ContentBundleSnapshotReader.Read(
                bundle,
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current));
            Assert.True(read.Success);
            foreach (CryBits.Content.Definitions.ClassDefinition definition in read.Snapshot!.Definitions.Classes.All)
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

        EditorPlayOutcome outcome = await service.StartAsync(
            new EditorPlayRequest("project", _ => Task.FromResult(false)),
            TestContext.Current.CancellationToken);

        Assert.False(outcome.Success);
        Assert.Empty(builder.Requests);
        Assert.Empty(runner.Started);
        Assert.Contains(
            service.OutputLines,
            line => line.Contains("the project could not be saved", StringComparison.Ordinal));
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

        EditorPlayOutcome outcome = await service.StartAsync(
            new EditorPlayRequest("project", _ => Task.FromResult(true)),
            TestContext.Current.CancellationToken);

        Assert.False(outcome.Success);
        Assert.Empty(runner.Started);
        Assert.Contains(
            service.OutputLines,
            line => line.Contains("maps/village.json: the tile index is outside the palette", StringComparison.Ordinal));
        Assert.False(Directory.Exists(builder.Requests.Single().SessionFolder));
    }

    [Fact]
    public async Task Stop_kills_all_started_processes_and_removes_the_session_folder()
    {
        var runner = new FakePlayProcessRunner();
        runner.OnStart = runner.ActLikeTheRealPrograms;
        var builder = new FakePlayGameBuilder();
        using var service = new EditorPlayService(Options(), runner, builder);
        Assert.True((await StartAsync(service)).Success);

        FakePlayProcess server = runner.Find("--listen");
        FakePlayProcess client = runner.Find("--user");
        string session = builder.Requests.Single().SessionFolder;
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
        var runner = new FakePlayProcessRunner();
        runner.OnStart = runner.ActLikeTheRealPrograms;
        var service = new EditorPlayService(Options(), runner, new FakePlayGameBuilder());
        Assert.True((await StartAsync(service)).Success);

        FakePlayProcess server = runner.Find("--listen");
        FakePlayProcess client = runner.Find("--user");

        service.Dispose();

        Assert.True(server.Killed);
        Assert.True(client.Killed);
        Assert.True(server.Disposed);
        Assert.True(client.Disposed);
    }

    [Fact]
    public async Task Server_crash_stops_the_client_and_reports_the_problem()
    {
        var runner = new FakePlayProcessRunner();
        runner.OnStart = runner.ActLikeTheRealPrograms;
        var builder = new FakePlayGameBuilder();
        using var service = new EditorPlayService(Options(), runner, builder);
        Assert.True((await StartAsync(service)).Success);
        FakePlayProcess server = runner.Find("--listen");
        FakePlayProcess client = runner.Find("--user");
        string session = builder.Requests.Single().SessionFolder;

        server.Complete(1);

        await WaitUntilAsync(
            () => !service.IsActive && client.Killed && !Directory.Exists(session),
            TimeSpan.FromSeconds(5));
        Assert.Contains(
            service.OutputLines,
            line => line.Contains("The server stopped (exit code 1).", StringComparison.Ordinal));
        Assert.True(client.Killed);
        Assert.False(Directory.Exists(session));
    }

    [Fact]
    public async Task Client_window_close_stops_the_server()
    {
        var runner = new FakePlayProcessRunner();
        runner.OnStart = runner.ActLikeTheRealPrograms;
        using var service = new EditorPlayService(Options(), runner, new FakePlayGameBuilder());
        Assert.True((await StartAsync(service)).Success);
        FakePlayProcess server = runner.Find("--listen");
        FakePlayProcess client = runner.Find("--user");

        client.Complete(0);

        await WaitUntilAsync(() => !service.IsActive && server.Killed, TimeSpan.FromSeconds(5));
        Assert.Contains(
            service.OutputLines,
            line => line.Contains("The game window closed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Setup_failure_stops_the_server_and_reports_the_problem()
    {
        var runner = new FakePlayProcessRunner();
        runner.OnStart = (spec, process) =>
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
        };
        using var service = new EditorPlayService(Options(), runner, new FakePlayGameBuilder());

        EditorPlayOutcome outcome = await StartAsync(service);

        Assert.False(outcome.Success);
        Assert.Null(runner.FindOrDefault("--user"));
        Assert.True(runner.Find("--listen").Killed);
        Assert.Contains(
            service.OutputLines,
            line => line.Contains("[setup:error] The account could not be created.", StringComparison.Ordinal));
        Assert.False(service.IsActive);
    }

    [Fact]
    public async Task Build_with_missing_start_map_reports_the_problem()
    {
        await WithStarterGameAsync(async project =>
        {
            string session = Directory.CreateTempSubdirectory("crybits-play-test-").FullName;
            try
            {
                PlayBuildResult result = await new EditorPlayGameBuilder().BuildAsync(
                    new PlayBuildRequest(
                        project,
                        session,
                        new MapId(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001")),
                        "missing map"),
                    TestContext.Current.CancellationToken);

                Assert.False(result.Success);
                Assert.Contains(result.Problems, problem => problem.Contains("not in the saved project", StringComparison.Ordinal));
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
        string project = Directory.CreateTempSubdirectory("crybits-play-empty-").FullName;
        string session = Directory.CreateTempSubdirectory("crybits-play-test-").FullName;
        try
        {
            PlayBuildResult result = await new EditorPlayGameBuilder().BuildAsync(
                new PlayBuildRequest(project, session),
                TestContext.Current.CancellationToken);

            Assert.False(result.Success);
            Assert.NotEmpty(result.Problems);
        }
        finally
        {
            Directory.Delete(project, recursive: true);
            Directory.Delete(session, recursive: true);
        }
    }

    private static EditorPlayOptions Options() => new()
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
            TestContext.Current.CancellationToken);

    private static string ArgumentAfter(PlayProcessSpec spec, string name)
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
        string project = StarterGameCopy.Create();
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
