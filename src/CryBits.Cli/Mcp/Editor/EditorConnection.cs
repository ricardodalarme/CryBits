using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace CryBits.Cli.Mcp.Editor;

/// <summary>
/// One connection to the editor: a headless process over its standard pipe, or an open editor window over
/// its local named pipe after the user agrees (ADR-084).
/// </summary>
/// <remarks>
/// Both transports speak the same JSON-lines protocol. Calls are serialized because one editor answers one
/// request at a time. A headless process prefixes each reply with <c>@editor </c>; any other output goes to
/// its log.
/// </remarks>
public sealed class EditorConnection : IAsyncDisposable
{
    private const string ReplyPrefix = "@editor ";
    private const int MaximumLogLines = 300;

    private readonly Process? _process;
    private readonly StreamWriter? _input;
    private readonly Channel<string>? _replies;
    private readonly NamedPipeClientStream? _pipe;
    private readonly StreamReader? _reader;
    private readonly StreamWriter? _writer;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly SemaphoreSlim _turn = new(1, 1);
    private bool _disposed;

    private EditorConnection(Process process)
    {
        _process = process;
        _input = process.StandardInput;
        _replies = Channel.CreateUnbounded<string>();
        _ = Task.Run(ReadRepliesAsync);
        _ = Task.Run(ReadErrorsAsync);
    }

    private EditorConnection(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        _reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        _writer = new StreamWriter(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true)
        {
            AutoFlush = true,
        };
    }

    /// <summary>Whether this connection is attached to an open editor window rather than a headless editor process.</summary>
    public bool IsLive => _pipe is not null;

    /// <summary>Whether the connected editor is still running.</summary>
    public bool IsRunning
    {
        get
        {
            if (_disposed)
            {
                return false;
            }

            if (_pipe is not null)
            {
                return _pipe.IsConnected;
            }

            try
            {
                return _process is not null && !_process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <summary>Builds the editor and starts one headless editor process.</summary>
    /// <param name="repository">The checkout that holds the editor.</param>
    /// <param name="ct">Cancels the build and start.</param>
    /// <returns>The running editor connection.</returns>
    public static async Task<EditorConnection> StartAsync(Repository repository, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var program = await repository.BuildAsync("CryBits.Editor", ct).ConfigureAwait(false);
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = repository.Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(program);
        start.ArgumentList.Add("--agent");
        start.ArgumentList.Add("stdio");
        var process = Process.Start(start) ?? throw new InvalidOperationException("The editor process did not start.");
        return new EditorConnection(process);
    }

    /// <summary>
    /// Connects to the open editor window serving <paramref name="project"/> and asks the user to confirm.
    /// </summary>
    /// <param name="project">The project folder open in the editor.</param>
    /// <param name="client">The assistant name shown in the confirmation prompt and activity bar.</param>
    /// <param name="ct">Cancels connecting or waiting for user confirmation.</param>
    /// <returns>The live connection and the editor's initial snapshot.</returns>
    public static async Task<(EditorConnection Connection, JsonNode Snapshot)> AttachAsync(
        string project,
        string client,
        CancellationToken ct
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        var descriptorPath = DescriptorPath(project);
        if (!File.Exists(descriptorPath))
        {
            throw new InvalidOperationException(
                $"No open editor is accepting assistant connections for '{project}'. Open the project in CryBits Editor and click Assistant first."
            );
        }

        string pipeName;
        string token;
        try
        {
            using var descriptor = JsonDocument.Parse(
                await File.ReadAllTextAsync(descriptorPath, ct).ConfigureAwait(false)
            );
            pipeName = descriptor.RootElement.TryGetProperty("pipe", out var pipeElement)
                ? pipeElement.GetString() ?? string.Empty
                : string.Empty;
            token = descriptor.RootElement.TryGetProperty("token", out var tokenElement)
                ? tokenElement.GetString() ?? string.Empty
                : string.Empty;
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            throw new InvalidOperationException(
                $"Could not read the open editor descriptor at '{descriptorPath}'.",
                exception
            );
        }

        if (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException($"The open editor descriptor for '{project}' is incomplete.");
        }

        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(5000, ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or IOException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException(
                $"Could not connect to the open editor for '{project}'. Make sure the editor is open and Assistant is turned on.",
                exception
            );
        }

        var connection = new EditorConnection(pipe);
        try
        {
            var label = string.IsNullOrWhiteSpace(client) ? "AI assistant" : client.Trim();
            var snapshot = await connection
                .RequestAsync(
                    new JsonObject
                    {
                        ["command"] = "connect",
                        ["token"] = token,
                        ["client"] = label,
                    },
                    ct
                )
                .ConfigureAwait(false);
            return (connection, snapshot);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The newest lines a headless editor wrote to its log.</summary>
    /// <param name="lines">How many lines.</param>
    /// <returns>The text.</returns>
    public string Log(int lines) => string.Join('\n', _log.TakeLast(lines));

    /// <summary>Sends one request and waits for its reply.</summary>
    /// <param name="request">The request object.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The result node.</returns>
    /// <exception cref="InvalidOperationException">The editor refused the request or stopped.</exception>
    public async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _turn.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(120));
            try
            {
                if (IsLive)
                {
                    return await RequestLiveAsync(request, deadline.Token).ConfigureAwait(false);
                }

                return await RequestProcessAsync(request, deadline.Token).ConfigureAwait(false);
            }
            catch (ChannelClosedException exception)
            {
                throw new InvalidOperationException("The editor process closed.\n" + Log(20), exception);
            }
            catch (IOException exception)
            {
                throw new InvalidOperationException("The open editor disconnected the assistant.", exception);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new InvalidOperationException(
                    IsLive
                        ? "The open editor did not answer in time."
                        : "The editor did not answer in time.\n" + Log(20)
                );
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (IsLive)
        {
            await DisposeLiveAsync().ConfigureAwait(false);
        }
        else
        {
            await DisposeProcessAsync().ConfigureAwait(false);
        }

        _turn.Dispose();
    }

    /// <summary>Computes the local discovery file path for one project folder.</summary>
    /// <param name="project">The project folder path.</param>
    /// <returns>The absolute discovery descriptor path.</returns>
    public static string DescriptorPath(string project)
    {
        var canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(project));
        var key = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? canonical.ToLowerInvariant() : canonical;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        var custom = Environment.GetEnvironmentVariable("CRYBITS_EDITOR_BRIDGE_DIR");
        var folder = string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Path.GetTempPath(), "crybits-live-editors")
            : custom;
        return Path.Combine(folder, hash + ".json");
    }

    private async Task<JsonNode> RequestLiveAsync(JsonObject request, CancellationToken ct)
    {
        if (_disposed || _pipe is null || !_pipe.IsConnected)
        {
            throw new InvalidOperationException("The connection to the open editor was closed.");
        }

        await _writer!.WriteLineAsync(request.ToJsonString().AsMemory(), ct).ConfigureAwait(false);
        var line = await _reader!.ReadLineAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The open editor disconnected the assistant.");
        return ReadReply(line, live: true);
    }

    private async Task<JsonNode> RequestProcessAsync(JsonObject request, CancellationToken ct)
    {
        await _input!.WriteLineAsync(request.ToJsonString().AsMemory(), ct).ConfigureAwait(false);
        await _input.FlushAsync(ct).ConfigureAwait(false);
        var line = await _replies!.Reader.ReadAsync(ct).ConfigureAwait(false);
        return ReadReply(line, live: false);
    }

    private static JsonNode ReadReply(string line, bool live)
    {
        var reply = JsonNode.Parse(line);
        if (reply is not JsonObject answer)
        {
            throw new InvalidOperationException(
                live ? "The open editor sent an unreadable reply." : "The editor sent an unreadable reply."
            );
        }

        if (answer["ok"]?.GetValue<bool>() == false)
        {
            throw new InvalidOperationException(
                (string?)answer["error"]
                    ?? (live ? "The open editor refused the request." : "The editor refused the request.")
            );
        }

        return answer["result"]?.DeepClone() ?? new JsonObject();
    }

    private async Task DisposeProcessAsync()
    {
        try
        {
            if (_process is not null && !_process.HasExited)
            {
                await _input!
                    .WriteLineAsync( /*lang=json,strict*/
                        "{\"command\":\"close\"}"
                    )
                    .ConfigureAwait(false);
                await _input.FlushAsync().ConfigureAwait(false);
            }
        }
        catch (Exception exception)
            when (exception is IOException or ObjectDisposedException or InvalidOperationException) { }

        try
        {
            _input!.Close();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException) { }

        try
        {
            if (_process is not null && !_process.HasExited)
            {
                await _process
                    .WaitForExitAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(5))
                    .ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is TimeoutException or InvalidOperationException)
        {
            try
            {
                if (_process is not null && !_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    await _process
                        .WaitForExitAsync(CancellationToken.None)
                        .WaitAsync(TimeSpan.FromSeconds(2))
                        .ConfigureAwait(false);
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            catch (TimeoutException) { }
        }

        _process?.Dispose();
    }

    private async Task DisposeLiveAsync()
    {
        try
        {
            if (_pipe is { IsConnected: true })
            {
                await _writer!
                    .WriteLineAsync( /*lang=json,strict*/
                        "{\"command\":\"disconnect\"}"
                    )
                    .ConfigureAwait(false);
            }
        }
        catch (Exception exception)
            when (exception is IOException or ObjectDisposedException or InvalidOperationException) { }

        _reader!.Dispose();
        try
        {
            await _writer!.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception is IOException or ObjectDisposedException or InvalidOperationException) { }

        await _pipe!.DisposeAsync().ConfigureAwait(false);
    }

    private async Task ReadRepliesAsync()
    {
        try
        {
            while (await _process!.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (line.StartsWith(ReplyPrefix, StringComparison.Ordinal))
                {
                    _replies!.Writer.TryWrite(line[ReplyPrefix.Length..]);
                }
                else
                {
                    Keep(line);
                }
            }
        }
        finally
        {
            _replies!.Writer.TryComplete();
        }
    }

    private async Task ReadErrorsAsync()
    {
        try
        {
            while (await _process!.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                Keep(line);
            }
        }
        catch (ObjectDisposedException) { }
    }

    private void Keep(string line)
    {
        _log.Enqueue(line);
        while (_log.Count > MaximumLogLines)
        {
            _log.TryDequeue(out _);
        }
    }
}
