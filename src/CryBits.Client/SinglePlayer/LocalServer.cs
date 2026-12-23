using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace CryBits.Client.SinglePlayer;

/// <summary>
/// Starts the real server program for one player on this computer.
/// </summary>
/// <remarks>
/// The client never contains server rules (ADR-068): single-player is the server program, a SQLite file and
/// the ordinary loopback connection, so collision, combat and saving are the same code as in an online game.
/// </remarks>
public sealed class LocalServer : IAsyncDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _log = new();
    private bool _disposed;

    private LocalServer(Process process, int port, string database, string serverProgram)
    {
        _process = process;
        Port = port;
        Database = database;
        ServerProgram = serverProgram;
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    /// <summary>The loopback UDP port the server listens on.</summary>
    public int Port { get; }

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

        string game = Path.GetFullPath(options.Game);
        string program = ResolveProgram(options.ServerProgram);
        string database = ResolveDatabase(options.Database, game);
        Directory.CreateDirectory(Path.GetDirectoryName(database)!);
        int port = FreeUdpPort();

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = game,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in (string[])
        [
            program,
            "--game", game,
            "--listen", "127.0.0.1",
            "--port", port.ToString(CultureInfo.InvariantCulture),
            "--database", "Data Source=" + database + ";Pooling=False",
            "--urls", "http://127.0.0.1:0",
            "--allow-loopback-trusted", "true",
            "--login-tls-enabled", "false",
            "--exit-on-eof",
        ])
        {
            start.ArgumentList.Add(argument);
        }

        Process process = Process.Start(start) ?? throw new InvalidOperationException("The server program did not start.");
        var server = new LocalServer(process, port, database, program);
        try
        {
            server.WaitForReady(cancellationToken);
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
                if (!_process.WaitForExit(15_000))
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit(5000);
                }
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException)
        {
            // The server already stopped or cannot be stopped; the process is released below.
        }

        _process.Dispose();
    }

    /// <summary>Finds the built server program, or returns the configured one.</summary>
    /// <param name="configured">An explicit program path, or <see langword="null"/>.</param>
    /// <returns>The path of the server program assembly.</returns>
    /// <exception cref="InvalidOperationException">No server program was found.</exception>
    public static string ResolveProgram(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (File.Exists(configured))
            {
                return Path.GetFullPath(configured);
            }

            throw new InvalidOperationException($"The server program '{configured}' does not exist.");
        }

        string? environment = Environment.GetEnvironmentVariable("CRYBITS_SERVER");
        if (!string.IsNullOrWhiteSpace(environment) && File.Exists(environment))
        {
            return Path.GetFullPath(environment);
        }

        var searched = new List<string>();
        var starts = new List<string> { AppContext.BaseDirectory, Environment.CurrentDirectory };
        foreach (string start in starts)
        {
            for (DirectoryInfo? folder = new(start); folder is not null; folder = folder.Parent)
            {
                string beside = Path.Combine(folder.FullName, "CryBits.Server.App.dll");
                searched.Add(beside);
                if (File.Exists(beside))
                {
                    return beside;
                }

                string built = Path.Combine(folder.FullName, "artifacts", "bin", "CryBits.Server.App", "debug", "CryBits.Server.App.dll");
                searched.Add(built);
                if (File.Exists(built))
                {
                    return built;
                }

                if (File.Exists(Path.Combine(folder.FullName, "CryBits.slnx")))
                {
                    break;
                }
            }
        }

        throw new InvalidOperationException(
            "The server program (CryBits.Server.App.dll) was not found. Build the solution, pass --server-program <file> or set it in CRYBITS_SERVER."
            + (searched.Count == 0 ? string.Empty : " Looked at: " + string.Join(", ", searched)));
    }

    private static string ResolveDatabase(string? configured, string game)
    {
        string path = string.IsNullOrWhiteSpace(configured)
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


    private void WaitForReady(CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        while (!_log.Any(static line => line.Contains("Application started", StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_process.HasExited)
            {
                throw new InvalidOperationException(
                    $"The server program stopped before it was ready (exit code {_process.ExitCode}):\n{Log(30)}");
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
