using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CryBits.Cli.Mcp.Editor;

/// <summary>Common transport for a headless editor process or an attached open editor window.</summary>
internal interface IEditorTransport : IAsyncDisposable
{
    bool IsRunning { get; }

    Task<JsonNode> RequestAsync(JsonObject request, CancellationToken ct);
}

/// <summary>
/// Connects to an already-open CryBits editor window over its local named pipe after the user agrees
/// (ADR-084).
/// </summary>
public sealed class LiveEditorConnection : IEditorTransport
{
    private readonly NamedPipeClientStream _pipe;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private bool _disposed;

    private LiveEditorConnection(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        _reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        _writer = new StreamWriter(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true)
        {
            AutoFlush = true,
        };
    }

    /// <inheritdoc />
    public bool IsRunning => !_disposed && _pipe.IsConnected;

    /// <summary>
    /// Connects to the open editor window serving <paramref name="project"/> and asks the user to confirm.
    /// </summary>
    /// <param name="project">The project folder open in the editor.</param>
    /// <param name="client">The assistant name shown in the confirmation prompt and activity bar.</param>
    /// <param name="ct">Cancels connecting or waiting for user confirmation.</param>
    /// <returns>The live connection and the editor's initial snapshot.</returns>
    public static async Task<(LiveEditorConnection Connection, JsonNode Snapshot)> AttachAsync(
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

        var connection = new LiveEditorConnection(pipe);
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

    /// <summary>Sends one request to the open editor and waits for its reply.</summary>
    /// <param name="request">The command object.</param>
    /// <param name="ct">Cancels waiting for the reply.</param>
    /// <returns>The editor result node.</returns>
    public async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _turn.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_disposed || !_pipe.IsConnected)
            {
                throw new InvalidOperationException("The connection to the open editor was closed.");
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(120));
            try
            {
                await _writer.WriteLineAsync(request.ToJsonString().AsMemory(), deadline.Token).ConfigureAwait(false);
                var line = await _reader.ReadLineAsync(deadline.Token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The open editor disconnected the assistant.");

                var reply = JsonNode.Parse(line);
                if (reply is not JsonObject answer)
                {
                    throw new InvalidOperationException("The open editor sent an unreadable reply.");
                }

                if (answer["ok"]?.GetValue<bool>() == false)
                {
                    throw new InvalidOperationException(
                        (string?)answer["error"] ?? "The open editor refused the request."
                    );
                }

                return answer["result"]?.DeepClone() ?? new JsonObject();
            }
            catch (IOException exception)
            {
                throw new InvalidOperationException("The open editor disconnected the assistant.", exception);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new InvalidOperationException("The open editor did not answer in time.");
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
            if (_pipe.IsConnected)
            {
                await _writer
                    .WriteLineAsync( /*lang=json,strict*/
                        "{\"command\":\"disconnect\"}"
                    )
                    .ConfigureAwait(false);
            }
        }
        catch (Exception exception)
            when (exception is IOException or ObjectDisposedException or InvalidOperationException) { }

        _reader.Dispose();
        try
        {
            await _writer.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception is IOException or ObjectDisposedException or InvalidOperationException) { }

        await _pipe.DisposeAsync().ConfigureAwait(false);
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
}
