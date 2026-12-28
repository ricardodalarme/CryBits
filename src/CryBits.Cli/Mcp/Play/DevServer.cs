using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using CryBits.Cli.Services;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Cli.Mcp.Play;

/// <summary>A compiled game, a temporary database and a real development server program on a free local port.</summary>
public sealed class DevServer : IDisposable
{
    private readonly Lock _logGate = new();
    private readonly List<string> _log = [];
    private readonly SemaphoreSlim _console = new(1, 1);
    private readonly string _program;
    private Process _process;

    private DevServer(string folder, string program, Process process, int port, int loginPort)
    {
        Folder = folder;
        _program = program;
        _process = process;
        Port = port;
        LoginPort = loginPort;
    }

    /// <summary>The temporary folder holding the compiled game and the database.</summary>
    public string Folder { get; }

    /// <summary>The UDP port on this computer.</summary>
    public int Port { get; private set; }

    /// <summary>The development world seed the server was started with.</summary>
    public ulong Seed { get; private set; } = 1;

    /// <summary>The game project the server was built from.</summary>
    public string Game { get; private init; } = string.Empty;

    /// <summary>The revision that project was compiled as.</summary>
    public ContentRevision Revision { get; private init; }

    /// <summary>Whether the development tick loop is paused.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>The TLS login TCP port on this computer.</summary>
    public int LoginPort { get; private set; }

    /// <summary>The generated pinned login certificate fingerprint from the server log, or empty until printed.</summary>
    public string Fingerprint
    {
        get
        {
            const string Marker = "pinned fingerprint (SHA-256): ";
            string? line;
            lock (_logGate)
            {
                line = _log.LastOrDefault(entry => entry.Contains(Marker, StringComparison.Ordinal));
            }

            return line is null
                ? string.Empty
                : line[(line.IndexOf(Marker, StringComparison.Ordinal) + Marker.Length)..].Trim();
        }
    }

    /// <summary>Whether the server program is still running.</summary>
    public bool IsRunning => !_process.HasExited;

    /// <summary>Compiles the sample game, builds the server and starts it.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running server.</returns>
    public static Task<DevServer> StartAsync(Repository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return StartAsync(repository, Path.Combine(repository.Root, "samples", "StarterGame"), cancellationToken);
    }

    /// <summary>Compiles the sample game, builds the server and starts it with a world seed.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="seed">The deterministic world seed.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="module">A module under the sample's <c>modules</c> folder to build and add, or empty for none.</param>
    /// <returns>The running server.</returns>
    public static Task<DevServer> StartAsync(
        Repository repository,
        ulong seed,
        CancellationToken cancellationToken,
        string module = ""
    )
    {
        ArgumentNullException.ThrowIfNull(repository);
        return StartAsync(
            repository,
            Path.Combine(repository.Root, "samples", "StarterGame"),
            seed,
            cancellationToken,
            module
        );
    }

    /// <summary>Compiles a game project, with its modules, builds the server and starts it.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="game">The game project folder. Its <c>modules/*.dll</c> run with full trust.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running server.</returns>
    public static Task<DevServer> StartAsync(Repository repository, string game, CancellationToken cancellationToken) =>
        StartAsync(repository, game, 1, cancellationToken);

    /// <summary>Compiles a game project with its modules and starts a development server with a world seed.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="game">The game project folder. Its <c>modules/*.dll</c> run with full trust.</param>
    /// <param name="seed">The deterministic world seed.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="module">A module under the game's <c>modules</c> folder to build and add, or empty for none.</param>
    /// <returns>The running server.</returns>
    public static async Task<DevServer> StartAsync(
        Repository repository,
        string game,
        ulong seed,
        CancellationToken cancellationToken,
        string module = ""
    )
    {
        var folder = Directory.CreateTempSubdirectory("crybits-mcp-").FullName;
        var revision = ContentRevision.New();
        if (module.Length == 0)
        {
            BuildGame(game, folder, revision);
        }
        else
        {
            var staging = Directory.CreateTempSubdirectory("crybits-mcp-module-").FullName;
            try
            {
                await StageModuleAsync(repository, game, module, staging, cancellationToken).ConfigureAwait(false);
                BuildGame(game, folder, revision, staging);
            }
            finally
            {
                DeleteStaging(staging);
            }
        }

        var program = await repository.BuildAsync("CryBits.Server.App", cancellationToken).ConfigureAwait(false);
        var port = FreeUdpPort();
        var loginPort = FreeTcpPort();
        var process = Launch(folder, program, port, loginPort, seed);
        var server = new DevServer(folder, program, process, port, loginPort)
        {
            Seed = seed,
            Game = game,
            Revision = revision,
        };
        server.Hook(process);
        await server.WaitForStartAsync(process, cancellationToken).ConfigureAwait(false);
        return server;
    }

    /// <summary>Reads the newest lines the server wrote.</summary>
    /// <param name="lines">How many.</param>
    /// <returns>The text.</returns>
    public string Log(int lines)
    {
        lock (_logGate)
        {
            return string.Join('\n', _log.TakeLast(lines));
        }
    }

    /// <summary>Pauses the development tick loop.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The server's confirmation line.</returns>
    public async Task<string> PauseAsync(CancellationToken cancellationToken = default)
    {
        var line = Check(
            await SendConsoleAsync("pause", "Development server paused.", cancellationToken).ConfigureAwait(false)
        );
        IsPaused = true;
        return line;
    }

    /// <summary>Resumes the development tick loop.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The server's confirmation line.</returns>
    public async Task<string> ResumeAsync(CancellationToken cancellationToken = default)
    {
        var line = Check(
            await SendConsoleAsync("resume", "Development server resumed.", cancellationToken).ConfigureAwait(false)
        );
        IsPaused = false;
        return line;
    }

    /// <summary>Pauses if needed and runs exactly the requested number of ticks.</summary>
    /// <param name="ticks">The positive number of ticks.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The tick that ran last.</returns>
    public async Task<long> StepAsync(int ticks, CancellationToken cancellationToken = default)
    {
        if (ticks <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ticks), "The number of ticks must be positive.");
        }

        var line = Check(
            await SendConsoleAsync(
                    FormattableString.Invariant($"step {ticks}"),
                    "Development server stepped.",
                    cancellationToken
                )
                .ConfigureAwait(false)
        );
        var tick = line.LastIndexOf("tick=", StringComparison.Ordinal);
        if (
            tick < 0
            || !long.TryParse(
                line.AsSpan(tick + "tick=".Length).Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var value
            )
        )
        {
            throw new InvalidOperationException($"The server did not report its tick: {line}");
        }

        IsPaused = true;
        return value;
    }

    /// <summary>Runs one host administrative command on the server console and returns its answer line.</summary>
    /// <param name="command">The console command line.</param>
    /// <param name="expects">A marker the success answer contains, such as <c>role=</c>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The answer line, including an <c>error[...]</c> line when the command was refused.</returns>
    public Task<string> AdminAsync(string command, string expects, CancellationToken cancellationToken = default) =>
        SendConsoleAsync(command, expects, cancellationToken);

    /// <summary>Restarts the server process on the same compiled game and database with a new world seed.</summary>
    /// <param name="seed">The deterministic world seed.</param>
    /// <param name="cancellationToken">Cancels the restart.</param>
    /// <returns>The running server.</returns>
    public async Task RestartAsync(ulong seed, CancellationToken cancellationToken = default)
    {
        await StopGracefullyAsync(cancellationToken).ConfigureAwait(false);
        lock (_logGate)
        {
            _log.Clear();
        }

        var port = FreeUdpPort();
        var loginPort = FreeTcpPort();
        var process = Launch(Folder, _program, port, loginPort, seed);
        _process = process;
        Port = port;
        LoginPort = loginPort;
        Seed = seed;
        IsPaused = false;
        Hook(process);
        await WaitForStartAsync(process, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(5000);
            }
        }
        finally
        {
            _process.Dispose();
            _console.Dispose();
        }

        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Windows reports a file that is in use, such as a loaded module, with either exception.
            // A temporary folder that is still locked is left to the system.
        }
    }

    private static string Check(string line) =>
        line.StartsWith("error[", StringComparison.Ordinal) ? throw new InvalidOperationException(line) : line;

    private static Process Launch(string folder, string program, int port, int loginPort, ulong seed)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] arguments =
        [
            program,
            "--game",
            folder,
            "--listen",
            "127.0.0.1",
            "--port",
            port.ToString(CultureInfo.InvariantCulture),
            "--database",
            $"Data Source={Path.Combine(folder, "server.db")}",
            "--urls",
            "http://127.0.0.1:0",
            "--development",
            "true",
            "--seed",
            seed.ToString(CultureInfo.InvariantCulture),
            "--record",
            Path.Combine(folder, "recording.jsonl"),
            "--exit-on-eof",
            "--login-host",
            "127.0.0.1",
            "--login-port",
            loginPort.ToString(CultureInfo.InvariantCulture),
        ];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start) ?? throw new InvalidOperationException("The server did not start.");
    }

    private void Hook(Process process)
    {
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    private async Task WaitForStartAsync(Process process, CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        bool started;
        while (true)
        {
            lock (_logGate)
            {
                started = _log.Any(static line => line.Contains("Application started", StringComparison.Ordinal));
            }

            if (started && Fingerprint.Length == 64)
            {
                return;
            }

            if (process.HasExited || waited.Elapsed > TimeSpan.FromSeconds(60))
            {
                var log = Log(20);
                Dispose();
                throw new InvalidOperationException("The server did not start:\n" + log);
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task StopGracefullyAsync(CancellationToken cancellationToken)
    {
        if (_process.HasExited)
        {
            return;
        }

        try
        {
            _process.StandardInput.Close();
            await _process
                .WaitForExitAsync(cancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(5), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                try
                {
                    await _process
                        .WaitForExitAsync(cancellationToken)
                        .WaitAsync(TimeSpan.FromSeconds(5), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // The process did not exit after the kill; the caller still gets control back.
                }
            }
        }
    }

    private async Task<string> SendConsoleAsync(string command, string expected, CancellationToken cancellationToken)
    {
        await _console.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            int start;
            lock (_logGate)
            {
                start = _log.Count;
            }

            await _process.StandardInput.WriteLineAsync(command).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);

            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < TimeSpan.FromSeconds(15))
            {
                lock (_logGate)
                {
                    for (var index = start; index < _log.Count; index++)
                    {
                        var line = _log[index];
                        if (
                            line.Contains(expected, StringComparison.Ordinal)
                            || line.StartsWith("error[", StringComparison.Ordinal)
                        )
                        {
                            return line;
                        }
                    }
                }

                if (_process.HasExited)
                {
                    throw new InvalidOperationException("The development server stopped before answering:\n" + Log(20));
                }

                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }

            throw new InvalidOperationException($"The development server did not answer '{command}'.\n{Log(20)}");
        }
        finally
        {
            _console.Release();
        }
    }

    // Windows keeps a module's assembly locked while this process has it loaded.
    private static void DeleteStaging(string staging)
    {
        try
        {
            Directory.Delete(staging, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The system clears its temporary folder.
        }
    }

    // What `crybits build --modules` takes: the module's assemblies and, beside them, its content.
    private static async Task StageModuleAsync(
        Repository repository,
        string game,
        string module,
        string staging,
        CancellationToken cancellationToken
    )
    {
        var modules = Path.Combine(game, ModuleFolder.Name);
        var source = Path.Combine(modules, module);
        string[] projects =
            Path.GetFileName(module) == module && Directory.Exists(source)
                ?
                [
                    .. Directory
                        .GetDirectories(source)
                        .SelectMany(static part => Directory.GetFiles(part, "*.csproj"))
                        .Order(StringComparer.Ordinal),
                ]
                : [];
        if (projects.Length == 0)
        {
            var known = Directory.Exists(modules) ? Directory.GetDirectories(modules).Select(Path.GetFileName) : [];
            throw new InvalidOperationException(
                $"There is no module '{module}'. The modules are: {string.Join(", ", known)}."
            );
        }

        // Its own output: the checkout's build of the same module may be loaded or being copied.
        var output = Path.Combine(repository.Root, "artifacts", "play-modules");
        foreach (var project in projects)
        {
            var assembly = await repository.BuildProjectAsync(project, output, cancellationToken).ConfigureAwait(false);
            File.Copy(assembly, Path.Combine(staging, Path.GetFileName(assembly)));
        }

        var content = Path.Combine(source, "content");
        if (!Directory.Exists(content))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(content, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(staging, Path.GetRelativePath(content, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }

    private static void BuildGame(string source, string output, ContentRevision revision, string? modules = null)
    {
        var result = new ContentBuildService().Build(
            source,
            ContentBuildService.DefaultAssetRoot(source),
            output,
            revision,
            modules
        );
        if (!result.Success)
        {
            throw new InvalidOperationException(
                "The game does not build:\n" + string.Join('\n', result.Diagnostics.Select(static d => d.Message))
            );
        }
    }

    private static int FreeUdpPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    private static int FreeTcpPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    private void Keep(object sender, DataReceivedEventArgs line)
    {
        if (line.Data is null)
        {
            return;
        }

        lock (_logGate)
        {
            _log.Add(line.Data);
            if (_log.Count > 10_000)
            {
                _log.RemoveRange(0, _log.Count - 10_000);
            }
        }
    }
}
