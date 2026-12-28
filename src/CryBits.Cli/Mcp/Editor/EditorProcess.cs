using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace CryBits.Cli.Mcp.Editor;

/// <summary>
/// One headless editor process connected through its private standard-input/output pipe.
/// </summary>
/// <remarks>
/// Standard output carries replies prefixed with <c>@editor </c>; any other output goes to the log. Calls
/// are serialized because one process answers one request at a time.
/// </remarks>
public sealed class EditorProcess : IEditorTransport
{
    private const string ReplyPrefix = "@editor ";

    private readonly Process _process;
    private readonly StreamWriter _input;
    private readonly Channel<string> _replies = Channel.CreateUnbounded<string>();
    private readonly ConcurrentQueue<string> _log = new();
    private readonly SemaphoreSlim _turn = new(1, 1);
    private bool _disposed;

    private EditorProcess(Process process)
    {
        _process = process;
        _input = process.StandardInput;
        _ = Task.Run(ReadRepliesAsync);
        _ = Task.Run(ReadErrorsAsync);
    }

    /// <summary>Builds the editor and starts one headless editor process.</summary>
    /// <param name="repository">The checkout that holds the editor.</param>
    /// <param name="ct">Cancels the build and start.</param>
    /// <returns>The running editor.</returns>
    public static async Task<EditorProcess> StartAsync(Repository repository, CancellationToken ct)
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
        return new EditorProcess(process);
    }

    /// <summary>Whether the editor process is still running.</summary>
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

    /// <summary>The newest lines the editor wrote.</summary>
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
                await _input.WriteLineAsync(request.ToJsonString().AsMemory(), deadline.Token).ConfigureAwait(false);
                await _input.FlushAsync(deadline.Token).ConfigureAwait(false);
                var line = await _replies.Reader.ReadAsync(deadline.Token).ConfigureAwait(false);
                var reply = JsonNode.Parse(line);
                if (reply is not JsonObject answer)
                {
                    throw new InvalidOperationException("The editor sent an unreadable reply.");
                }

                if (answer["ok"]?.GetValue<bool>() == false)
                {
                    throw new InvalidOperationException((string?)answer["error"] ?? "The editor refused the request.");
                }

                return answer["result"]?.DeepClone() ?? new JsonObject();
            }
            catch (ChannelClosedException exception)
            {
                throw new InvalidOperationException("The editor process closed.\n" + Log(20), exception);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new InvalidOperationException("The editor did not answer in time.\n" + Log(20));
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
        try
        {
            if (!_process.HasExited)
            {
                await _input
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
            _input.Close();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException) { }

        try
        {
            if (!_process.HasExited)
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
                if (!_process.HasExited)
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

        _process.Dispose();
        _turn.Dispose();
    }

    private async Task ReadRepliesAsync()
    {
        try
        {
            while (await _process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (line.StartsWith(ReplyPrefix, StringComparison.Ordinal))
                {
                    _replies.Writer.TryWrite(line[ReplyPrefix.Length..]);
                }
                else
                {
                    Keep(line);
                }
            }
        }
        finally
        {
            _replies.Writer.TryComplete();
        }
    }

    private async Task ReadErrorsAsync()
    {
        try
        {
            while (await _process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                Keep(line);
            }
        }
        catch (ObjectDisposedException) { }
    }

    private void Keep(string line)
    {
        _log.Enqueue(line);
        while (_log.Count > 300)
        {
            _log.TryDequeue(out _);
        }
    }
}
