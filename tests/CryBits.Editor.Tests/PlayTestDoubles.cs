using System.Collections.Concurrent;
using CryBits.Core.Processes;
using CryBits.Editor.Services.Play;

namespace CryBits.Editor.Tests;

/// <summary>A controllable process the fake runner starts.</summary>
internal sealed class FakePlayProcess : IRunningProcess
{
    private readonly ConcurrentQueue<ProcessOutputLine> _output = new();
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FakePlayProcess(ProcessSpec spec, int id)
    {
        Spec = spec;
        Id = id;
    }

    public ProcessSpec Spec { get; }

    public int Id { get; }

    public bool HasExited
    {
        get => field || _exit.Task.IsCompletedSuccessfully;
        private set;
    }

    public int ExitCode
    {
        get => _exit.Task.IsCompletedSuccessfully ? _exit.Task.Result : field;
        private set;
    }

    public bool Killed { get; private set; }

    public bool Disposed { get; private set; }

    public void Emit(string text, bool isError = false) => _output.Enqueue(new ProcessOutputLine(isError, text));

    public void Complete(int code)
    {
        ExitCode = code;
        HasExited = true;
        _exit.TrySetResult(code);
    }

    public IReadOnlyList<ProcessOutputLine> DrainOutput()
    {
        var lines = new List<ProcessOutputLine>();
        while (_output.TryDequeue(out var line))
        {
            lines.Add(line);
        }

        return lines;
    }

    public Task WriteLineAsync(string line, CancellationToken cancellationToken) => Task.CompletedTask;

    public void CloseInput() { }

    public Task<int> WaitForExitAsync(CancellationToken cancellationToken) => _exit.Task.WaitAsync(cancellationToken);

    public void Kill()
    {
        Killed = true;
        Complete(-1);
    }

    public bool WaitForExit(int milliseconds) => HasExited;

    public void Dispose() => Disposed = true;
}

/// <summary>A process runner that hands out controllable fake processes.</summary>
internal sealed class FakePlayProcessRunner : IProcessRunner
{
    private int _nextId = 1000;

    public List<FakePlayProcess> Started { get; } = [];

    public Action<ProcessSpec, FakePlayProcess>? OnStart { get; set; }

    public IRunningProcess Start(ProcessSpec spec)
    {
        var process = new FakePlayProcess(spec, Interlocked.Increment(ref _nextId));
        lock (Started)
        {
            Started.Add(process);
        }

        OnStart?.Invoke(spec, process);
        return process;
    }

    public FakePlayProcess Find(params string[] arguments)
    {
        lock (Started)
        {
            return Started.Single(process => arguments.All(argument => process.Spec.Arguments.Contains(argument)));
        }
    }

    public FakePlayProcess? FindOrDefault(params string[] arguments)
    {
        lock (Started)
        {
            return Started.FirstOrDefault(process =>
                arguments.All(argument => process.Spec.Arguments.Contains(argument))
            );
        }
    }

    /// <summary>The behaviour the Play flow expects from the real programs, without starting them.</summary>
    public static void ActLikeTheRealPrograms(ProcessSpec spec, FakePlayProcess process)
    {
        if (spec.Arguments.Contains("--listen"))
        {
            process.Emit("Application started. Press Ctrl+C to shut down.");
        }
        else if (spec.Arguments.Contains("--script"))
        {
            process.Emit("Account created. EditorHero is ready.");
            process.Complete(0);
        }
    }
}

/// <summary>A game builder that records its requests and returns a scripted result.</summary>
internal sealed class FakePlayGameBuilder : IPlayGameBuilder
{
    public List<PlayBuildRequest> Requests { get; } = [];

    public bool Success { get; set; } = true;

    public IReadOnlyList<string> Problems { get; set; } = [];

    public Task<PlayBuildResult> BuildAsync(PlayBuildRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Requests.Add(request);
        Directory.CreateDirectory(request.SessionFolder);
        var gameFolder = Path.Combine(request.SessionFolder, "game");
        Directory.CreateDirectory(gameFolder);
        return Task.FromResult(new PlayBuildResult(Success, gameFolder, Problems));
    }
}

/// <summary>A Play service that records the shell's requests without starting processes.</summary>
internal sealed class FakeEditorPlayService : IEditorPlayService
{
    private readonly List<string> _output = [];

    public bool IsActive { get; set; }

    public string Status { get; set; } = "Idle";

    public IReadOnlyList<string> OutputLines => [.. _output];

    public event EventHandler? Changed;

    public List<EditorPlayRequest> Requests { get; } = [];

    public Func<EditorPlayRequest, CancellationToken, Task<EditorPlayOutcome>>? OnStart { get; set; }

    public int StopCalls { get; private set; }

    public bool Disposed { get; private set; }

    public async Task<EditorPlayOutcome> StartAsync(EditorPlayRequest request, CancellationToken ct = default)
    {
        Requests.Add(request);
        if (OnStart is not null)
        {
            return await OnStart(request, ct).ConfigureAwait(false);
        }

        if (!await request.SaveAsync(ct).ConfigureAwait(false))
        {
            return new EditorPlayOutcome(false, "Not saved.");
        }

        IsActive = true;
        Status = "Playing";
        _output.Add("[editor] Playing");
        Changed?.Invoke(this, EventArgs.Empty);
        return new EditorPlayOutcome(true, "Playing.");
    }

    public void Stop()
    {
        StopCalls++;
        IsActive = false;
        Status = "Stopped";
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        Disposed = true;
        Stop();
    }

    public void Emit(string line)
    {
        _output.Add(line);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
