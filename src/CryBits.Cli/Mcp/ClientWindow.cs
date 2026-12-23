using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace CryBits.Cli.Mcp;

/// <summary>A real client window that takes one command at a time and says what is on screen.</summary>
public sealed class ClientWindow : IDisposable
{
    private const string ReplyMarker = "@agent ";

    // The longest command wait inside the client is 40 seconds; 'wait' and 'hold' say their own.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(75);

    private readonly Process _process;
    private readonly Channel<string> _replies = Channel.CreateUnbounded<string>();
    private readonly ConcurrentQueue<string> _log = new();

    private ClientWindow(Process process, string picture)
    {
        _process = process;
        PicturePath = picture;
    }

    /// <summary>Where <c>screenshot</c> writes for this window.</summary>
    public string PicturePath { get; }

    /// <summary>The headless player to bring back when the window closes, or empty.</summary>
    public string Player { get; init; } = string.Empty;

    /// <summary>Starts a client program.</summary>
    /// <param name="program">The built client.</param>
    /// <param name="folder">The compiled game.</param>
    /// <param name="arguments">The client's options besides <c>--game</c> and <c>--agent</c>.</param>
    /// <param name="player">The headless player this window replaces, or empty.</param>
    /// <returns>The window.</returns>
    public static ClientWindow Start(string program, string folder, IEnumerable<string> arguments, string player)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in (string[])[program, "--game", folder, "--agent", "stdio", .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        Process process = Process.Start(start) ?? throw new InvalidOperationException("The client did not start.");
        var window = new ClientWindow(process, Path.Combine(folder, $"window-{process.Id}.png")) { Player = player };
        process.OutputDataReceived += window.Receive;
        process.ErrorDataReceived += window.Receive;
        process.Exited += (_, _) => window._replies.Writer.TryComplete();
        process.EnableRaisingEvents = true;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return window;
    }

    /// <summary>Sends one command and waits until the window answers.</summary>
    /// <param name="command">A script command, or <c>look</c>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>Why the command failed, or <see langword="null"/>, and what is on screen.</returns>
    public async Task<(string? Error, string Text)> SendAsync(string command, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Patience);
        try
        {
            await _process.StandardInput.WriteLineAsync(command.AsMemory(), deadline.Token).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(deadline.Token).ConfigureAwait(false);
            string line = await _replies.Reader.ReadAsync(deadline.Token).ConfigureAwait(false);
            JsonNode reply = JsonNode.Parse(line)!;
            return ((string?)reply["error"], (string)reply["text"]!);
        }
        catch (Exception exception) when (exception is ChannelClosedException or IOException)
        {
            throw new InvalidOperationException("The client window closed.\n" + string.Join('\n', _log.TakeLast(15)), exception);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A late answer would be read as the answer to the next command, so the window is not kept.
            Dispose();
            throw new InvalidOperationException($"The client window did not answer '{command}' and was closed.");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.Close();
                if (!_process.WaitForExit(5000))
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or ObjectDisposedException)
        {
            // Already gone or already disposed.
        }

        _process.Dispose();
    }

    private void Receive(object sender, DataReceivedEventArgs line)
    {
        if (line.Data is not { } text)
        {
            return;
        }

        if (text.StartsWith(ReplyMarker, StringComparison.Ordinal))
        {
            _replies.Writer.TryWrite(text[ReplyMarker.Length..]);
        }
        else
        {
            _log.Enqueue(text);
            while (_log.Count > 100)
            {
                _log.TryDequeue(out _);
            }
        }
    }
}
