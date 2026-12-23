using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using CryBits.Cli.Services;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;

namespace CryBits.Cli.Mcp;

/// <summary>A compiled game, a temporary database and a real server program on a free local port.</summary>
public sealed class DevServer : IDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _log = new();

    private DevServer(string folder, Process process, int port)
    {
        Folder = folder;
        _process = process;
        Port = port;
    }

    /// <summary>The temporary folder holding the compiled game and the database.</summary>
    public string Folder { get; }

    /// <summary>The UDP port on this computer.</summary>
    public int Port { get; }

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

    /// <summary>Compiles a game project, with its modules, builds the server and starts it.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="game">The game project folder. Its <c>modules/*.dll</c> run with full trust.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running server.</returns>
    public static async Task<DevServer> StartAsync(
        Repository repository,
        string game,
        CancellationToken cancellationToken)
    {
        string folder = Directory.CreateTempSubdirectory("crybits-mcp-").FullName;
        BuildGame(game, folder);
        string program = await repository.BuildAsync("CryBits.Server.App", cancellationToken).ConfigureAwait(false);
        int port = FreeUdpPort();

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
            "--game", folder,
            "--listen", "127.0.0.1",
            "--port", port.ToString(CultureInfo.InvariantCulture),
            "--database", $"Data Source={Path.Combine(folder, "server.db")}",
            "--urls", "http://127.0.0.1:0",
        ];
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        Process process = Process.Start(start) ?? throw new InvalidOperationException("The server did not start.");
        var server = new DevServer(folder, process, port);
        process.OutputDataReceived += server.Keep;
        process.ErrorDataReceived += server.Keep;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var waited = Stopwatch.StartNew();
        while (!server._log.Any(static line => line.Contains("Application started", StringComparison.Ordinal)))
        {
            if (process.HasExited || waited.Elapsed > TimeSpan.FromSeconds(60))
            {
                string log = server.Log(20);
                server.Dispose();
                throw new InvalidOperationException("The server did not start:\n" + log);
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        return server;
    }

    /// <summary>The newest lines the server wrote.</summary>
    /// <param name="lines">How many.</param>
    /// <returns>The text.</returns>
    public string Log(int lines) => string.Join('\n', _log.TakeLast(lines));

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit(5000);
        }

        _process.Dispose();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // A temporary folder that is still locked is left to the system.
        }
    }

    private static void BuildGame(string source, string output)
    {
        ContentBuildOutcome result = new ContentBuildService().Build(
            source,
            ContentBuildService.DefaultAssetRoot(source),
            output,
            ContentRevision.New());
        if (!result.Success)
        {
            throw new InvalidOperationException(
                "The game does not build:\n" + string.Join('\n', result.Diagnostics.Select(static d => d.Message)));
        }
    }

    private static int FreeUdpPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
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
