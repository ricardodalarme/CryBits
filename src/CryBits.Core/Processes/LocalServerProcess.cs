using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace CryBits.Core.Processes;

/// <summary>Starts the server program on this computer and stops it again.</summary>
/// <remarks>
/// The same argument builder, port choice, ready wait, fingerprint read and stop path serve the editor's
/// Play button, single-player and the agent play tools. The server prints a ready line and, when it uses a
/// per-run login certificate, a fingerprint line.
/// </remarks>
public sealed class LocalServerProcess : IDisposable
{
    private const string ReadyMarker = "Application started";
    private const string FingerprintMarker = "pinned fingerprint (SHA-256): ";
    private const int MaximumLogLines = 10_000;

    private readonly IRunningProcess _process;
    private readonly Lock _gate = new();
    private readonly Lock _drainGate = new();
    private readonly List<string> _lines = [];
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task<int> _exited;
    private readonly CancellationTokenSource _pumpLifetime = new();
    private readonly Task _pump;
    private readonly TimeSpan _readyTimeout;
    private readonly bool _requireFingerprint;
    private readonly Action<ProcessOutputLine>? _onOutput;
    private bool _started;
    private bool _fingerprinted;
    private bool _disposed;
    private int _firstLine;
    private int _outputCount;

    private LocalServerProcess(
        IRunningProcess process,
        int port,
        int loginPort,
        TimeSpan readyTimeout,
        bool requireFingerprint,
        Action<ProcessOutputLine>? onOutput
    )
    {
        _process = process;
        Port = port;
        LoginPort = loginPort;
        _readyTimeout = readyTimeout;
        _requireFingerprint = requireFingerprint;
        _onOutput = onOutput;
        _exited = process.WaitForExitAsync(CancellationToken.None);
        _pump = Task.Run(PumpAsync, CancellationToken.None);
    }

    /// <summary>The loopback UDP port the server listens on.</summary>
    public int Port { get; }

    /// <summary>The loopback TCP port players sign in on.</summary>
    public int LoginPort { get; }

    /// <summary>The certificate fingerprint the server printed, or empty until it prints one.</summary>
    public string Fingerprint
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }
        private set;
    } = string.Empty;

    /// <summary>Whether the server process is still running.</summary>
    public bool IsRunning
    {
        get
        {
            try
            {
                return !_disposed && !_process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <summary>The total number of output lines received so far.</summary>
    public int OutputCount
    {
        get
        {
            lock (_gate)
            {
                return _outputCount;
            }
        }
    }

    /// <summary>Picks a free loopback UDP port.</summary>
    /// <returns>The port number.</returns>
    public static int FreeUdpPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    /// <summary>Picks a free loopback TCP port.</summary>
    /// <returns>The port number.</returns>
    public static int FreeTcpPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    /// <summary>Starts the server program and waits until it is ready.</summary>
    /// <param name="options">What to start and how.</param>
    /// <param name="processes">Starts the process, or <see langword="null"/> for the real process runner.</param>
    /// <param name="onOutput">Receives every output line as it arrives.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running server.</returns>
    /// <exception cref="InvalidOperationException">The server stopped before it was ready or timed out.</exception>
    public static LocalServerProcess Start(
        LocalServerOptions options,
        IProcessRunner? processes = null,
        Action<ProcessOutputLine>? onOutput = null,
        CancellationToken cancellationToken = default
    ) => StartAsync(options, processes, onOutput, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Starts the server program and waits until it is ready.</summary>
    /// <param name="options">What to start and how.</param>
    /// <param name="processes">Starts the process, or <see langword="null"/> for the real process runner.</param>
    /// <param name="onOutput">Receives every output line as it arrives.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running server.</returns>
    /// <exception cref="InvalidOperationException">The server stopped before it was ready or timed out.</exception>
    public static async Task<LocalServerProcess> StartAsync(
        LocalServerOptions options,
        IProcessRunner? processes = null,
        Action<ProcessOutputLine>? onOutput = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        var port = options.Port ?? FreeUdpPort();
        var loginPort = options.LoginPort ?? FreeTcpPort();
        var (file, leading) = EngineProgram.Command(options.Program, options.Dotnet);
        var arguments = new List<string>(leading)
        {
            "--game",
            options.GameFolder,
            "--listen",
            "127.0.0.1",
            "--port",
            port.ToString(CultureInfo.InvariantCulture),
            "--database",
            options.Database,
            "--urls",
            "http://127.0.0.1:0",
            "--login-host",
            "127.0.0.1",
            "--login-port",
            loginPort.ToString(CultureInfo.InvariantCulture),
        };
        if (options.ExitOnEof)
        {
            arguments.Add("--exit-on-eof");
        }

        if (options.Development)
        {
            arguments.Add("--development");
            arguments.Add("true");
        }

        if (options.Seed is { } seed)
        {
            arguments.Add("--seed");
            arguments.Add(seed.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(options.RecordPath))
        {
            arguments.Add("--record");
            arguments.Add(options.RecordPath);
        }

        if (!string.IsNullOrWhiteSpace(options.LoginTlsDirectory))
        {
            arguments.Add("--Server:Network:LoginTls:DataDirectory");
            arguments.Add(options.LoginTlsDirectory);
        }

        var runner = processes ?? new SystemProcessRunner();
        var process = runner.Start(new ProcessSpec(file, [.. arguments], options.GameFolder));
        var server = new LocalServerProcess(
            process,
            port,
            loginPort,
            options.ReadyTimeout,
            options.RequireFingerprint,
            onOutput
        );
        try
        {
            await server.WaitForReadyAsync(cancellationToken).ConfigureAwait(false);
            return server;
        }
        catch
        {
            server.Dispose();
            throw;
        }
    }

    /// <summary>The newest output lines, oldest first.</summary>
    /// <param name="lines">How many lines.</param>
    /// <returns>The lines joined by newlines.</returns>
    public string Log(int lines)
    {
        lock (_gate)
        {
            return string.Join('\n', _lines.TakeLast(lines));
        }
    }

    /// <summary>The output lines received after the first <paramref name="after"/> lines.</summary>
    /// <param name="after">How many lines to skip, as an <see cref="OutputCount"/>.</param>
    /// <returns>The newer lines, oldest first.</returns>
    public IReadOnlyList<string> LinesSince(int after)
    {
        lock (_gate)
        {
            var skip = after - _firstLine;
            if (skip >= _lines.Count)
            {
                return [];
            }

            return [.. _lines.Skip(System.Math.Max(0, skip))];
        }
    }

    /// <summary>Writes one line to the server console.</summary>
    /// <param name="line">The command line.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public Task WriteLineAsync(string line, CancellationToken cancellationToken = default) =>
        _process.WriteLineAsync(line, cancellationToken);

    /// <summary>Waits until the server process exits.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The exit code.</returns>
    public Task<int> WaitForExitAsync(CancellationToken cancellationToken = default) =>
        _exited.WaitAsync(cancellationToken);

    /// <summary>Stops the server by closing its input, killing it when it does not stop in time.</summary>
    /// <param name="timeout">How long a graceful stop may take.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the server stopped.</returns>
    public async Task StopAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (_disposed || _process.HasExited)
        {
            return;
        }

        try
        {
            _process.CloseInput();
            await _process
                .WaitForExitAsync(cancellationToken)
                .WaitAsync(timeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception
                    is TimeoutException
                        or OperationCanceledException
                        or IOException
                        or InvalidOperationException
            )
        {
            cancellationToken.ThrowIfCancellationRequested();
            Kill();
        }
    }

    /// <summary>Stops the server by closing its input, killing it when it does not stop in time.</summary>
    /// <param name="timeout">How long a graceful stop may take.</param>
    public void Stop(TimeSpan timeout)
    {
        if (_disposed || _process.HasExited)
        {
            return;
        }

        try
        {
            _process.CloseInput();
            if (!_process.WaitForExit((int)timeout.TotalMilliseconds))
            {
                Kill();
            }
        }
        catch (Exception exception)
            when (exception is IOException or InvalidOperationException or ObjectDisposedException)
        {
            Kill();
        }
    }

    /// <summary>Stops the server process immediately.</summary>
    public void Kill()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill();
            }

            _process.WaitForExit(5000);
        }
        catch (Exception exception)
            when (exception
                    is InvalidOperationException
                        or ObjectDisposedException
                        or System.ComponentModel.Win32Exception
            )
        {
            // The process already exited or cannot be stopped.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Kill();
        _pumpLifetime.Cancel();
        try
        {
            _pump.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // The pump only ends when the server stops.
        }

        _pumpLifetime.Dispose();
        try
        {
            _process.Dispose();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            // Already disposed.
        }
    }

    private async Task WaitForReadyAsync(CancellationToken cancellationToken)
    {
        using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var timeout = Task.Delay(_readyTimeout, delayCancellation.Token);
        var finished = await Task.WhenAny(_ready.Task, _exited, timeout).ConfigureAwait(false);
        await delayCancellation.CancelAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (finished == _ready.Task)
        {
            return;
        }

        DrainOnce();
        if (finished == _exited)
        {
            var code = await _exited.ConfigureAwait(false);
            throw new InvalidOperationException(
                FormattableString.Invariant($"The server stopped before it was ready (exit code {code}):\n{Log(30)}")
            );
        }

        throw new InvalidOperationException(
            FormattableString.Invariant(
                $"The server did not start within {_readyTimeout.TotalSeconds} seconds:\n{Log(30)}"
            )
        );
    }

    private async Task PumpAsync()
    {
        var token = _pumpLifetime.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                DrainOnce();
                if (_process.HasExited)
                {
                    DrainOnce();
                    return;
                }

                await Task.Delay(40, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The server was stopped.
        }
        catch (ObjectDisposedException)
        {
            // The process was disposed while stopping.
        }
    }

    private void DrainOnce()
    {
        lock (_drainGate)
        {
            foreach (var line in _process.DrainOutput())
            {
                lock (_gate)
                {
                    _lines.Add(line.Text);
                    _outputCount++;
                    if (_lines.Count > MaximumLogLines)
                    {
                        _lines.RemoveAt(0);
                        _firstLine++;
                    }

                    var at = line.Text.IndexOf(FingerprintMarker, StringComparison.Ordinal);
                    if (at >= 0 && line.Text[(at + FingerprintMarker.Length)..].Trim() is { Length: > 0 } found)
                    {
                        Fingerprint = found;
                        _fingerprinted = true;
                    }

                    if (line.Text.Contains(ReadyMarker, StringComparison.Ordinal))
                    {
                        _started = true;
                    }

                    if (_started && (!_requireFingerprint || _fingerprinted))
                    {
                        _ready.TrySetResult();
                    }
                }

                _onOutput?.Invoke(line);
            }
        }
    }
}
