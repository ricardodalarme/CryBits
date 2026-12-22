using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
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
    public static async Task<DevServer> StartAsync(Repository repository, CancellationToken cancellationToken)
    {
        string folder = Directory.CreateTempSubdirectory("crybits-mcp-").FullName;
        BuildGame(repository, folder);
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

    /// <summary>
    /// Runs a real client window logged in as an account, which writes one picture and closes.
    /// </summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="account">The account to log in with.</param>
    /// <param name="character">The character to enter with.</param>
    /// <param name="open">Windows to open, comma separated.</param>
    /// <param name="cancellationToken">Cancels and stops the client.</param>
    /// <returns>The PNG.</returns>
    public async Task<byte[]> PictureAsync(
        Repository repository,
        string account,
        string character,
        string open,
        CancellationToken cancellationToken)
    {
        string program = await repository.BuildAsync("CryBits.Client.App", cancellationToken).ConfigureAwait(false);
        string picture = Path.Combine(Folder, "picture.png");
        File.Delete(picture);

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] arguments =
        [
            program,
            "--game", Folder,
            "--server", string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{Port}"),
            "--user", account,
            "--password", Player.Password,
            "--character", character,
            "--screenshot", picture,
            "--after", "4",
        ];
        foreach (string argument in open.Length == 0 ? arguments : [.. arguments, "--open", open])
        {
            start.ArgumentList.Add(argument);
        }

        using Process client = Process.Start(start) ?? throw new InvalidOperationException("The client did not start.");
        Task<string> output = client.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> error = client.StandardError.ReadToEndAsync(cancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(40));
        try
        {
            await client.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            client.Kill(entireProcessTree: true);
            throw new InvalidOperationException("The client did not write a picture within 40 seconds.");
        }

        return File.Exists(picture)
            ? await File.ReadAllBytesAsync(picture, cancellationToken).ConfigureAwait(false)
            : throw new InvalidOperationException($"The client wrote no picture.\n{await output}{await error}");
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

    private static void BuildGame(Repository repository, string output)
    {
        string source = Path.Combine(repository.Root, "samples", "StarterGame");
        ContentCompileResult result = ContentCompiler.Compile(new ContentCompileRequest(
            source,
            Path.Combine(source, "assets"),
            ContentRevision.New(),
            ContentSchemaVersion.Current,
            Strict: true,
            Path.Combine(output, "content.cbz")));
        if (!result.Success)
        {
            throw new InvalidOperationException(
                "The sample game does not compile:\n" + string.Join('\n', result.Diagnostics.Select(static d => d.Message)));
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
