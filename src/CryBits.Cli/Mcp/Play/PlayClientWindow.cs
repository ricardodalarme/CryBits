using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace CryBits.Cli.Mcp.Play;

/// <summary>A real client window that takes one command at a time and says what is on screen.</summary>
public sealed class PlayClientWindow : IDisposable
{
    private const string ReplyMarker = "@agent ";

    // The longest command wait inside the client is 40 seconds; 'wait' and 'hold' say their own.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(75);

    private readonly TextWriter _commands;
#pragma warning disable CA2213 // Dispose can run from SendAsync while UseAsync holds _turn; it is released afterwards.
    private readonly SemaphoreSlim _turn = new(1, 1);
#pragma warning restore CA2213
    private readonly TimeSpan _patience;
    private Process? _process;
    private readonly Channel<string> _replies = Channel.CreateUnbounded<string>();
    private readonly ConcurrentQueue<string> _log = new();

    /// <summary>Talks to a window over its input; <see cref="Receive(string)"/> takes what it prints.</summary>
    /// <param name="commands">The window's standard input.</param>
    /// <param name="picturePath">Where the window is asked to write pictures.</param>
    /// <param name="patience">The longest wait for one answer, or <see langword="null"/> for the default.</param>
    public PlayClientWindow(TextWriter commands, string picturePath, TimeSpan? patience = null)
    {
        _commands = commands;
        PicturePath = picturePath;
        _patience = patience ?? Patience;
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
    public static PlayClientWindow Start(string program, string folder, IEnumerable<string> arguments, string player)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in (string[])[program, "--game", folder, "--agent", "stdio", .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("The client did not start.");
        var window = new PlayClientWindow(process.StandardInput, Path.Combine(folder, $"window-{process.Id}.png"))
        {
            Player = player,
            _process = process,
        };
        process.OutputDataReceived += (_, line) => window.Receive(line.Data);
        process.ErrorDataReceived += (_, line) => window.Receive(line.Data);
        process.Exited += (_, _) => window._replies.Writer.TryComplete();
        process.EnableRaisingEvents = true;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return window;
    }

    /// <summary>Why a step from an agent is not sent to a window, or <see langword="null"/>.</summary>
    /// <param name="step">The command line.</param>
    public static string? Refusal(string step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            return "A step is one line; send several steps instead.";
        }

        // Pictures go where the tool says, and close_window ends a window.
        var command = step.Trim().Split(' ')[0];
        return command is "screenshot" or "quit" ? $"'{command}' is not a step of use_window." : null;
    }

    /// <summary>
    /// Runs steps until one fails, then takes a picture. Calls on one window wait for each other.
    /// </summary>
    /// <param name="steps">Script commands; none only looks.</param>
    /// <param name="picture">Whether to write <see cref="PicturePath"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>Why a step failed, or <see langword="null"/>, and what is on screen.</returns>
    /// <exception cref="InvalidOperationException">A step is refused, or the window closed.</exception>
    public async Task<(string? Error, string Text)> UseAsync(
        IReadOnlyList<string> steps,
        bool picture,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Select(Refusal).FirstOrDefault(static refusal => refusal is not null) is { } refused)
        {
            throw new InvalidOperationException(refused);
        }

        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (string? Error, string Text) seen = (null, string.Empty);
            foreach (var step in steps.Count == 0 ? ["look"] : steps)
            {
                seen = await SendAsync(step, cancellationToken).ConfigureAwait(false);
                if (seen.Error is not null)
                {
                    break;
                }
            }

            if (picture)
            {
                File.Delete(PicturePath);
                var after = await SendAsync("screenshot " + PicturePath, cancellationToken).ConfigureAwait(false);
                seen = (seen.Error ?? after.Error, after.Text);
            }

            return seen;
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task<(string? Error, string Text)> SendAsync(string command, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_patience);
        try
        {
            await _commands.WriteLineAsync(command.AsMemory(), deadline.Token).ConfigureAwait(false);
            await _commands.FlushAsync(deadline.Token).ConfigureAwait(false);
            var line = await _replies.Reader.ReadAsync(deadline.Token).ConfigureAwait(false);
            var reply = JsonNode.Parse(line)!;
            return ((string?)reply["error"], (string)reply["text"]!);
        }
        catch (Exception exception) when (exception is ChannelClosedException or IOException)
        {
            throw new InvalidOperationException(
                "The client window closed.\n" + string.Join('\n', _log.TakeLast(15)),
                exception
            );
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
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _commands.Dispose();
                if (!_process.WaitForExit(5000))
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
        }
        catch (Exception exception)
            when (exception is InvalidOperationException or IOException or ObjectDisposedException)
        {
            // Already gone or already disposed.
        }
        finally
        {
            _commands.Dispose();
            _process.Dispose();
        }
    }

    /// <summary>Takes one line the window printed.</summary>
    /// <param name="line">The line, or <see langword="null"/> at the end of its output.</param>
    public void Receive(string? line)
    {
        if (line is not { } text)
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
