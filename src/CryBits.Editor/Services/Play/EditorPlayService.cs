using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using CryBits.Core.Ids;
using CryBits.Core.Processes;

namespace CryBits.Editor.Services.Play;

/// <summary>One request to play the open project.</summary>
/// <param name="ProjectFolder">The folder of the open project.</param>
/// <param name="SaveAsync">Saves the open project and returns <see langword="true"/> when it is safe to build.</param>
/// <param name="StartMap">The map the author is editing, or <see langword="null"/>.</param>
/// <param name="StartMapName">A readable name for the start map in the log, or <see langword="null"/>.</param>
public sealed record EditorPlayRequest(
    string ProjectFolder,
    Func<CancellationToken, Task<bool>> SaveAsync,
    MapId? StartMap = null,
    string? StartMapName = null
);

/// <summary>The outcome of pressing Play.</summary>
/// <param name="Success">Whether the game started.</param>
/// <param name="Message">A human-readable summary.</param>
public sealed record EditorPlayOutcome(bool Success, string Message);

/// <summary>Starts, logs and stops the server and client the Play button owns.</summary>
public interface IEditorPlayService : IDisposable
{
    /// <summary>Whether a game session is running or starting.</summary>
    bool IsActive { get; }

    /// <summary>The current session status line.</summary>
    string Status { get; }

    /// <summary>The captured output and problems, oldest first.</summary>
    IReadOnlyList<string> OutputLines { get; }

    /// <summary>Raised when the status or output changed.</summary>
    event EventHandler? Changed;

    /// <summary>Saves, builds and starts the game, replacing any running session.</summary>
    /// <param name="request">What to play.</param>
    /// <param name="ct">Cancels the start.</param>
    /// <returns>The outcome.</returns>
    Task<EditorPlayOutcome> StartAsync(EditorPlayRequest request, CancellationToken ct = default);

    /// <summary>Stops every process the current session started.</summary>
    void Stop();
}

/// <summary>
/// The Play orchestration: save the project, compile a temporary game folder, start the real server, create
/// a test character and open the real client on the edited map.
/// </summary>
/// <remarks>
/// Every process started here is tracked and killed together, including when the server or client crashes
/// and when the editor process exits. The temporary game folder is removed on stop.
/// </remarks>
public sealed class EditorPlayService : IEditorPlayService
{
    private const int MaximumOutputLines = 500;

    private readonly EditorPlayOptions _options;
    private readonly IPlayProcessRunner _processes;
    private readonly IPlayGameBuilder _builder;
    private readonly Lock _lock = new();
    private readonly List<string> _output = [];
    private readonly List<IPlayProcess> _started = [];
    private CancellationTokenSource? _session;
    private string? _sessionFolder;
    private int _generation;
    private bool _stopping;
    private bool _disposed;

    /// <summary>Creates the service.</summary>
    /// <param name="options">Where the engine programs are and how the test game starts.</param>
    /// <param name="processes">Starts and stops the external programs.</param>
    /// <param name="builder">Compiles the saved project into a game folder.</param>
    public EditorPlayService(EditorPlayOptions options, IPlayProcessRunner processes, IPlayGameBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(builder);

        _options = options;
        _processes = processes;
        _builder = builder;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
    }

    /// <inheritdoc />
    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        private set;
    }

    /// <inheritdoc />
    public string Status
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        private set;
    } = "Idle";

    /// <inheritdoc />
    public IReadOnlyList<string> OutputLines
    {
        get
        {
            lock (_lock)
            {
                return [.. _output];
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public async Task<EditorPlayOutcome> StartAsync(EditorPlayRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(_disposed, this);

        StopCore(newStatus: null, notify: false);
        int generation;
        CancellationTokenSource session;
        lock (_lock)
        {
            generation = ++_generation;
            session = new CancellationTokenSource();
            _session = session;
            _stopping = false;
            IsActive = true;
            Status = "Starting…";
            _output.Clear();
            _started.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, session.Token);
        var token = linked.Token;
        try
        {
            AddLine("[editor] Saving the project…");
            if (!await request.SaveAsync(token).ConfigureAwait(false))
            {
                return Fail("Not playing: the project could not be saved.", generation);
            }

            AddLine("[editor] Building the game…");
            var sessionFolder = Directory.CreateTempSubdirectory("crybits-play-").FullName;
            lock (_lock)
            {
                _sessionFolder = sessionFolder;
            }

            var build = await _builder
                .BuildAsync(
                    new PlayBuildRequest(request.ProjectFolder, sessionFolder, request.StartMap, request.StartMapName),
                    token
                )
                .ConfigureAwait(false);
            foreach (var problem in build.Problems)
            {
                AddProblem(problem);
            }

            token.ThrowIfCancellationRequested();
            if (!build.Success)
            {
                return Fail("The game did not compile. Fix the problems shown in the Play output.", generation);
            }

            AddLine("[editor] Game folder: " + build.GameFolder);
            var serverProgram = await ProgramAsync(_options.ServerProject, _options.ServerProgram, generation, token)
                .ConfigureAwait(false);
            var clientProgram = await ProgramAsync(_options.ClientProject, _options.ClientProgram, generation, token)
                .ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            var port = (_options.AllocatePort ?? FreeUdpPort)();
            var loginPort = (_options.AllocateLoginPort ?? FreeTcpPort)().ToString(CultureInfo.InvariantCulture);
            AddLine(FormattableString.Invariant($"[editor] Starting the server on 127.0.0.1:{port}…"));
            var server = Track(
                _processes.Start(
                    Run(
                        serverProgram,
                        [
                            "--game",
                            build.GameFolder,
                            "--listen",
                            "127.0.0.1",
                            "--port",
                            port.ToString(CultureInfo.InvariantCulture),
                            "--login-host",
                            "127.0.0.1",
                            "--login-port",
                            loginPort,
                            "--database",
                            $"Data Source={Path.Combine(sessionFolder, "server.db")}",
                            "--urls",
                            "http://127.0.0.1:0",
                        ],
                        build.GameFolder
                    )
                ),
                generation
            );

            var serverReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = PumpAsync(server, "server", generation, serverReady, token);
            await WaitForServerAsync(server, serverReady, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            _ = WatchExitAsync(server, isServer: true, generation);
            AddLine(FormattableString.Invariant($"[editor] Server ready on 127.0.0.1:{port}."));

            var script = Path.Combine(sessionFolder, "provision.txt");
            await File.WriteAllTextAsync(script, ProvisionScript(), token).ConfigureAwait(false);
            AddLine("[editor] Creating the test account and character…");
            var setup = Track(
                _processes.Start(
                    Run(
                        clientProgram,
                        [
                            "--game",
                            build.GameFolder,
                            "--server",
                            FormattableString.Invariant($"127.0.0.1:{port}"),
                            "--login-port",
                            loginPort,
                            "--script",
                            script,
                        ],
                        build.GameFolder
                    )
                ),
                generation
            );
            var setupPump = PumpAsync(setup, "setup", generation, ready: null, token);
            int setupCode;
            try
            {
                setupCode = await setup
                    .WaitForExitAsync(token)
                    .WaitAsync(_options.ClientSetupTimeout, token)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                setup.Kill();
                setup.WaitForExit(5000);
                await setupPump.ConfigureAwait(false);
                return Fail(
                    "The test character was not created before the timeout. Check the Play output.",
                    generation
                );
            }

            await setupPump.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (setupCode != 0)
            {
                return Fail(
                    FormattableString.Invariant(
                        $"The test character could not be created (exit code {setupCode}). Check the Play output."
                    ),
                    generation
                );
            }

            var mapLabel = request.StartMapName
                ?? (request.StartMap is { IsEmpty: false } map ? map.Value.ToString("D") : "the class start map");
            AddLine(FormattableString.Invariant($"[editor] Opening the game window on {mapLabel}…"));
            var client = Track(
                _processes.Start(
                    Run(
                        clientProgram,
                        [
                            "--game",
                            build.GameFolder,
                            "--server",
                            FormattableString.Invariant($"127.0.0.1:{port}"),
                            "--login-port",
                            loginPort,
                            "--user",
                            _options.TestAccount,
                            "--password",
                            _options.TestPassword,
                            "--character",
                            _options.TestCharacter,
                        ],
                        build.GameFolder
                    )
                ),
                generation
            );
            _ = PumpAsync(client, "client", generation, ready: null, token);
            _ = WatchExitAsync(client, isServer: false, generation);

            lock (_lock)
            {
                Status = "Playing";
            }

            Changed?.Invoke(this, EventArgs.Empty);
            return new EditorPlayOutcome(true, "Playing. Close the game window or press Stop to end.");
        }
        catch (OperationCanceledException)
        {
            return new EditorPlayOutcome(false, "Stopped.");
        }
        catch (Exception exception)
            when (exception
                    is InvalidOperationException
                        or IOException
                        or TimeoutException
                        or UnauthorizedAccessException
            )
        {
            return Fail("Play failed: " + exception.Message, generation);
        }
    }

    /// <inheritdoc />
    public void Stop() => StopCore("Stopped", notify: true);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        StopCore("Stopped", notify: false);
    }

    private static int FreeTcpPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static int FreeUdpPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A locked temporary folder is left to the system.
        }
    }

    private static string Prefix(string role, bool isError) => "[" + role + (isError ? ":error" : string.Empty) + "] ";

    private async Task<string> ProgramAsync(string project, string? configured, int generation, CancellationToken token)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var beside = Path.Combine(_options.ProgramDirectory, project + ".dll");
        if (File.Exists(beside))
        {
            return beside;
        }

        var root = PlayPaths.FindRepositoryRoot(_options.RepositoryRoot);
        var program = Path.Combine(root, "artifacts", "bin", project, "debug", project + ".dll");
        if (!_options.BuildPrograms)
        {
            return program;
        }

        AddLine("[editor] Building " + project + "…");
        var build = Track(
            _processes.Start(
                new PlayProcessSpec(
                    _options.DotnetExecutable,
                    ["build", Path.Combine("src", project, project + ".csproj"), "--nologo", "-v", "q"],
                    root
                )
            ),
            generation
        );
        var pump = PumpAsync(build, "build", generation, ready: null, token);
        var code = await build.WaitForExitAsync(token).ConfigureAwait(false);
        await pump.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (code != 0)
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"{project} did not build (exit code {code}). Check the build output.")
            );
        }

        return program;
    }

    private PlayProcessSpec Run(string program, IReadOnlyList<string> arguments, string workingDirectory)
    {
        var (file, leading) = EngineProgram.Command(program, _options.DotnetExecutable);
        return new PlayProcessSpec(file, [.. leading, .. arguments], workingDirectory);
    }

    private async Task WaitForServerAsync(IPlayProcess server, TaskCompletionSource ready, CancellationToken token)
    {
        var exit = server.WaitForExitAsync(CancellationToken.None);
        var timeout = Task.Delay(_options.ServerStartTimeout, token);
        var finished = await Task.WhenAny(ready.Task, exit, timeout).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (finished == ready.Task)
        {
            return;
        }

        if (finished == exit)
        {
            var code = await exit.ConfigureAwait(false);
            throw new InvalidOperationException(
                FormattableString.Invariant($"The server stopped before it was ready (exit code {code}).")
            );
        }

        throw new TimeoutException("The server did not report that it started before the timeout.");
    }

    private async Task PumpAsync(
        IPlayProcess process,
        string role,
        int generation,
        TaskCompletionSource? ready,
        CancellationToken token
    )
    {
        try
        {
            while (true)
            {
                var exited = process.HasExited;
                foreach (var line in process.DrainOutput())
                {
                    AddLine(Prefix(role, line.IsError) + line.Text);
                    if (ready is not null && line.Text.Contains("Application started", StringComparison.Ordinal))
                    {
                        ready.TrySetResult();
                    }
                }

                if (exited || !IsCurrent(generation))
                {
                    return;
                }

                await Task.Delay(40, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The session stopped.
        }
        catch (ObjectDisposedException)
        {
            // The process was disposed while the session stopped.
        }
    }

    private async Task WatchExitAsync(IPlayProcess process, bool isServer, int generation)
    {
        int code;
        try
        {
            code = await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            return;
        }

        if (!IsCurrent(generation))
        {
            return;
        }

        if (isServer)
        {
            AddProblem(FormattableString.Invariant($"The server stopped (exit code {code})."));
            StopCore("The server stopped.", notify: true);
            return;
        }

        if (code != 0)
        {
            AddProblem(FormattableString.Invariant($"The game window closed with an error (exit code {code})."));
        }
        else
        {
            AddLine("[editor] The game window closed. Stopping the server.");
        }

        StopCore("Stopped", notify: true);
    }

    private IPlayProcess Track(IPlayProcess process, int generation)
    {
        lock (_lock)
        {
            if (_generation != generation || _stopping)
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Exception exception)
                    when (exception is InvalidOperationException or ObjectDisposedException or Win32Exception)
                {
                    // The process already exited or cannot be stopped.
                }

                process.Dispose();
                throw new OperationCanceledException();
            }

            _started.Add(process);
        }

        return process;
    }

    private bool IsCurrent(int generation)
    {
        lock (_lock)
        {
            return _generation == generation && !_stopping;
        }
    }

    private EditorPlayOutcome Fail(string message, int generation)
    {
        AddProblem(message);
        if (IsCurrent(generation))
        {
            StopCore(message, notify: true);
        }

        return new EditorPlayOutcome(false, message);
    }

    private void StopCore(string? newStatus, bool notify)
    {
        List<IPlayProcess> processes;
        CancellationTokenSource? session;
        string? folder;
        lock (_lock)
        {
            _generation++;
            _stopping = true;
            IsActive = false;
            session = _session;
            _session = null;
            processes = [.. _started];
            _started.Clear();
            folder = _sessionFolder;
            _sessionFolder = null;
            if (newStatus is not null)
            {
                Status = newStatus;
            }
        }

        try
        {
            session?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        session?.Dispose();
        foreach (var process in processes)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }

                process.WaitForExit(5000);
            }
            catch (Exception exception)
                when (exception is InvalidOperationException or ObjectDisposedException or Win32Exception)
            {
                // The process already exited or cannot be stopped.
            }

            try
            {
                process.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }
        }

        if (folder is not null)
        {
            DeleteFolder(folder);
        }

        if (notify)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void AddLine(string line)
    {
        lock (_lock)
        {
            _output.Add(line);
            if (_output.Count > MaximumOutputLines)
            {
                _output.RemoveAt(0);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void AddProblem(string problem) => AddLine("[problem] " + problem);

    private string ProvisionScript() =>
        string.Join(
            '\n',
            [
                "screen Login",
                "click RegisterButton",
                "screen Register",
                "type " + _options.TestAccount,
                "click Password",
                "type " + _options.TestPassword,
                "click Confirm",
                "type " + _options.TestPassword,
                "key Enter",
                "screen Characters",
                "click CharacterName",
                "type " + _options.TestCharacter,
                "click CreateButton",
                "screen Hud",
                "quit",
                string.Empty,
            ]
        );

    private void OnProcessExit(object? sender, EventArgs e) => StopCore(newStatus: null, notify: false);

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e) =>
        StopCore(newStatus: null, notify: false);
}
