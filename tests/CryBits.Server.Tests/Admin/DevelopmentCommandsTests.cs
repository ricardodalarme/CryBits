using CryBits.Core.Time;
using CryBits.Server.Admin;
using CryBits.Server.Ticking;

namespace CryBits.Server.Tests.Administration;

/// <summary>
/// Pause, step and seed are development-server controls: a normal server refuses them, and a development
/// server runs exactly the ticks asked for.
/// </summary>
public sealed class DevelopmentCommandsTests
{
    [Fact]
    public async Task Normal_server_refuses_pause_resume_and_step()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var control = new RecordingTickControl();
        var admin = new AdminService(
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            tickControl: control,
            development: false);

        foreach (var command in new[]
                 {
                     new AdminCommand("pause", []),
                     new AdminCommand("resume", []),
                     new AdminCommand("step", ["5"]),
                 })
        {
            var result = await admin.ExecuteAsync(command, ct);
            Assert.True(result.IsFailure, $"{command.Name} should be refused on a normal server.");
            Assert.Equal(AdminErrors.DevelopmentOnly, result.Error.Code);
        }

        Assert.Equal(0, control.PauseCalls);
        Assert.Equal(0, control.ResumeCalls);
        Assert.Empty(control.Steps);
    }

    [Fact]
    public async Task Development_server_pauses_resumes_and_steps_then_resumes_the_loop()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var control = new RecordingTickControl();
        var admin = new AdminService(
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            tickControl: control,
            development: true);

        var paused = await admin.ExecuteAsync(new AdminCommand("pause", []), ct);
        Assert.True(paused.IsSuccess, paused.IsFailure ? paused.Error.Message : null);
        Assert.Contains("paused", paused.Value.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, control.PauseCalls);

        var stepped = await admin.ExecuteAsync(new AdminCommand("step", ["12"]), ct);
        Assert.True(stepped.IsSuccess, stepped.IsFailure ? stepped.Error.Message : null);
        Assert.Equal([12], control.Steps);
        Assert.Equal("12", stepped.Value.Values["ticks"]);
        Assert.Equal("52", stepped.Value.Values["tick"]);

        var resumed = await admin.ExecuteAsync(new AdminCommand("resume", []), ct);
        Assert.True(resumed.IsSuccess, resumed.IsFailure ? resumed.Error.Message : null);
        Assert.Equal(1, control.ResumeCalls);
    }

    [Theory]
    [InlineData("step")]
    [InlineData("step zero")]
    [InlineData("step -2")]
    [InlineData("step lots")]
    public async Task Development_step_requires_a_positive_whole_number(string line)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var control = new RecordingTickControl();
        var admin = new AdminService(
            new FakeSessionManager(),
            new RecordingWorldRuntime(),
            tickControl: control,
            development: true);
        AdminConsoleParser.TryParse(line, out var command, out _);

        var result = await admin.ExecuteAsync(command, ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AdminErrors.InvalidArguments, result.Error.Code);
        Assert.Empty(control.Steps);
    }

    private sealed class RecordingTickControl : ITickControl
    {
        private Tick _lastTick = new(40);

        public bool IsPaused { get; private set; }

        public Tick LastTick => _lastTick;

        public int PauseCalls { get; private set; }

        public int ResumeCalls { get; private set; }

        public List<int> Steps { get; } = [];

        public Task PauseAsync(CancellationToken cancellationToken = default)
        {
            PauseCalls++;
            IsPaused = true;
            return Task.CompletedTask;
        }

        public void Resume()
        {
            ResumeCalls++;
            IsPaused = false;
        }

        public Task<Tick> StepAsync(int ticks, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticks);
            Steps.Add(ticks);
            IsPaused = true;
            _lastTick = new Tick(_lastTick.Value + ticks);
            return Task.FromResult(_lastTick);
        }
    }
}
