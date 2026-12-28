using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using CryBits.Client.Startup;
using CryBits.Core.Processes;

namespace CryBits.Client.Desktop.SinglePlayer;

/// <summary>
/// Starts the real server program for one player on this computer.
/// </summary>
/// <remarks>
/// The client never contains server rules (ADR-068): single-player is the server program on this computer and
/// a SQLite file, so signing in, collision, combat and saving are the same code as in an online game. The
/// server makes a login certificate for each run, outside the game folder, and the client pins it, so the
/// player types no fingerprint.
/// </remarks>
public sealed class LocalServer : IAsyncDisposable
{
    /// <summary>
    /// How long <see cref="Dispose"/> waits for the local server to flush saves and exit cleanly before
    /// terminating it. Exceeds the server's 30-second graceful shutdown budget.
    /// </summary>
    public static readonly TimeSpan ShutdownWait = TimeSpan.FromSeconds(35);

    private const string DatabaseLockSuffix = ".server-lock";
    private const string FingerprintLine = "Login certificate pinned fingerprint (SHA-256): ";
    private const string ServerLockBusyLine = "Another server or a repair is using this database.";

    private readonly Process _process;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly DirectoryInfo _certificate;
    private bool _disposed;

    private LocalServer(
        Process process,
        int port,
        int loginPort,
        DirectoryInfo certificate,
        string database,
        string serverProgram
    )
    {
        _process = process;
        _certificate = certificate;
        Port = port;
        LoginPort = loginPort;
        Database = database;
        ServerProgram = serverProgram;
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    /// <summary>The loopback UDP port the server listens on.</summary>
    public int Port { get; }

    /// <summary>The loopback TCP port players sign in on.</summary>
    public int LoginPort { get; }

    /// <summary>The fingerprint of the certificate this run of the server signs in with.</summary>
    public string Fingerprint { get; private set; } = string.Empty;

    /// <summary>The SQLite file the server saves to.</summary>
    public string Database { get; }

    /// <summary>The server program that was started.</summary>
    public string ServerProgram { get; }

    /// <summary>Whether the server program is still running.</summary>
    public bool IsRunning
    {
        get
        {
            try
            {
                return !_process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <summary>Points client connection settings at this server, pinned to its certificate.</summary>
    /// <param name="options">The settings to start from.</param>
    /// <returns>Settings that sign in to this server without asking the player anything.</returns>
    public ClientConnectionOptions Connect(ClientConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with
        {
            Host = "127.0.0.1",
            Port = Port,
            LoginHost = "127.0.0.1",
            LoginPort = LoginPort,
            TrustMode = null,
            Pin = Fingerprint,
            // The certificate lasts one run, so nothing about it is worth saving.
            PinStorePath = string.Empty,
        };
    }

    /// <summary>Starts a server program for the game folder of the options.</summary>
    /// <param name="options">The launch options; only the game, database and server program are read.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running server.</returns>
    /// <exception cref="InvalidOperationException">The server program cannot be found or did not start.</exception>
    /// <remarks>
    /// The start is synchronous so the client program stays on its main thread, which MonoGame requires
    /// before the window is created.
    /// </remarks>
    public static LocalServer Start(LaunchOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var game = Path.GetFullPath(options.Game);
        var program = ResolveProgram(options.ServerProgram);
        var database = ResolveDatabase(options.Database, game);
        Directory.CreateDirectory(Path.GetDirectoryName(database)!);
        EnsureDatabaseUnlocked(database);
        var port = FreeUdpPort();
        var loginPort = FreeTcpPort();
        var certificate = Directory.CreateTempSubdirectory("crybits-login-");

        var (file, leading) = EngineProgram.Command(program);
        var start = new ProcessStartInfo(file)
        {
            WorkingDirectory = game,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (
            var argument in (string[])
                [
                    .. leading,
                    "--game",
                    game,
                    "--listen",
                    "127.0.0.1",
                    "--port",
                    port.ToString(CultureInfo.InvariantCulture),
                    "--database",
                    "Data Source=" + database + ";Pooling=False",
                    "--urls",
                    "http://127.0.0.1:0",
                    "--login-port",
                    loginPort.ToString(CultureInfo.InvariantCulture),
                    "--Server:Network:LoginTls:DataDirectory",
                    certificate.FullName,
                    "--exit-on-eof",
                ]
        )
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("The server program did not start.");
        var server = new LocalServer(process, port, loginPort, certificate, database, program);
        try
        {
            server.WaitForReady(cancellationToken);
            server.ReadFingerprint();
            return server;
        }
        catch
        {
            server.Dispose();
            throw;
        }
    }

    /// <summary>The newest lines the server wrote.</summary>
    /// <param name="lines">How many lines.</param>
    /// <returns>The log text.</returns>
    public string Log(int lines) => string.Join('\n', _log.TakeLast(lines));

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Stops the server program gracefully, waiting for it to flush its saves.</summary>
    /// <remarks>
    /// Closing standard input asks the server to stop through its host lifetime, so the runtime drains
    /// sessions and flushes persistence before the process exits. A server that does not stop in time is
    /// killed.
    /// </remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.Close();
                if (!_process.WaitForExit((int)ShutdownWait.TotalMilliseconds))
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit(5000);
                }
            }
        }
        catch (Exception exception)
            when (exception
                    is InvalidOperationException
                        or System.ComponentModel.Win32Exception
                        or ObjectDisposedException
            )
        {
            // The server already stopped or cannot be stopped; the process is released below.
        }

        _process.Dispose();
        try
        {
            _certificate.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A temporary folder the system still holds is left for the system to clear.
        }
    }

    /// <summary>Finds the built server program, or returns the configured one.</summary>
    /// <param name="configured">An explicit program path, or <see langword="null"/>.</param>
    /// <returns>The path of the server program assembly.</returns>
    /// <exception cref="InvalidOperationException">No server program was found.</exception>
    public static string ResolveProgram(string? configured) =>
        ResolveProgram(
            configured,
            AppContext.BaseDirectory,
            Environment.CurrentDirectory,
            Environment.GetEnvironmentVariable("CRYBITS_SERVER"),
#if RELEASE
            preferRelease: true
#else
            preferRelease: false
#endif
        );

    /// <summary>
    /// Finds the built server program from an explicit path, <c>CRYBITS_SERVER</c>, beside the client
    /// executable, or under the repository <c>artifacts/bin/CryBits.Server.App</c> directory when
    /// <c>CryBits.slnx</c> is present.
    /// </summary>
    /// <param name="configured">An explicit program path, or <see langword="null"/>.</param>
    /// <param name="baseDirectory">The client executable directory.</param>
    /// <param name="currentDirectory">The working directory used to locate a repository root.</param>
    /// <param name="environmentProgram">The value of <c>CRYBITS_SERVER</c>, or <see langword="null"/>.</param>
    /// <param name="preferRelease">Whether to prefer the <c>release</c> artifact over <c>debug</c>.</param>
    /// <returns>The path of the server program assembly.</returns>
    /// <exception cref="InvalidOperationException">No server program was found.</exception>
    public static string ResolveProgram(
        string? configured,
        string baseDirectory,
        string currentDirectory,
        string? environmentProgram = null,
        bool preferRelease = false
    )
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (File.Exists(configured))
            {
                return Path.GetFullPath(configured);
            }

            throw new InvalidOperationException($"The server program '{configured}' does not exist.");
        }

        if (!string.IsNullOrWhiteSpace(environmentProgram) && File.Exists(environmentProgram))
        {
            return Path.GetFullPath(environmentProgram);
        }

        var searched = new List<string>();
        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            var beside = Path.Combine(baseDirectory, "CryBits.Server.App.dll");
            searched.Add(beside);
            if (File.Exists(beside))
            {
                return Path.GetFullPath(beside);
            }
        }

        string[] configurations = preferRelease ? ["release", "debug"] : ["debug", "release"];
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in (string[])[baseDirectory, currentDirectory])
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            for (DirectoryInfo? folder = new(start); folder is not null; folder = folder.Parent)
            {
                if (!File.Exists(Path.Combine(folder.FullName, "CryBits.slnx")))
                {
                    continue;
                }

                if (seenRoots.Add(folder.FullName))
                {
                    foreach (var configuration in configurations)
                    {
                        var built = Path.Combine(
                            folder.FullName,
                            "artifacts",
                            "bin",
                            "CryBits.Server.App",
                            configuration,
                            "CryBits.Server.App.dll"
                        );
                        searched.Add(built);
                        if (File.Exists(built))
                        {
                            return Path.GetFullPath(built);
                        }
                    }
                }

                break;
            }
        }

        throw new InvalidOperationException(
            "The server program (CryBits.Server.App.dll) was not found. Build the solution, pass --server-program <file> or set it in CRYBITS_SERVER."
                + (searched.Count == 0 ? string.Empty : " Looked at: " + string.Join(", ", searched))
        );
    }

    private static void EnsureDatabaseUnlocked(string database)
    {
        var lockPath = Path.GetFullPath(database) + DatabaseLockSuffix;
        try
        {
            using var probe = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new InvalidOperationException(
                $"Another game or server is already using the save file '{database}'. Close it before starting single-player."
            );
        }
    }

    private static string ResolveDatabase(string? configured, string game)
    {
        var path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(game, "single-player.db")
            : Path.GetFullPath(configured);
        return path;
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

    private void ReadFingerprint()
    {
        foreach (var line in _log)
        {
            var at = line.IndexOf(FingerprintLine, StringComparison.Ordinal);
            // An empty value would switch the certificate check off, so it is no fingerprint.
            if (at >= 0 && line[(at + FingerprintLine.Length)..].Trim() is { Length: > 0 } found)
            {
                Fingerprint = found;
                return;
            }
        }

        throw new InvalidOperationException("The server program did not print its login certificate:\n" + Log(30));
    }

    private void WaitForReady(CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        while (!_log.Any(static line => line.Contains("Application started", StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_process.HasExited)
            {
                var output = Log(30);
                if (output.Contains(ServerLockBusyLine, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Another game or server is already using the save file '{Database}'. Close it before starting single-player."
                    );
                }

                throw new InvalidOperationException(
                    $"The server program stopped before it was ready (exit code {_process.ExitCode}):\n{output}"
                );
            }

            if (waited.Elapsed > TimeSpan.FromSeconds(60))
            {
                throw new InvalidOperationException("The server program did not start within 60 seconds:\n" + Log(30));
            }

            Thread.Sleep(100);
        }
    }

    private void Keep(object sender, DataReceivedEventArgs line)
    {
        if (line.Data is null)
        {
            return;
        }

        _log.Enqueue(line.Data);
        while (_log.Count > 500)
        {
            _log.TryDequeue(out _);
        }
    }
}
