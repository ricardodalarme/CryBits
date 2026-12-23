using System.Collections.Concurrent;

namespace CryBits.Client.Script;

/// <summary>
/// Reads an agent's commands on its own thread, so the game sees that the pipe closed even while a command
/// is still running.
/// </summary>
public sealed class AgentInput
{
    private readonly ConcurrentQueue<string> _lines = new();
    private volatile bool _closed;

    /// <summary>Whether the input ended, which means whoever started the window is gone.</summary>
    public bool Closed => _closed;

    /// <summary>Starts reading.</summary>
    /// <param name="reader">The input.</param>
    /// <returns>The queue of commands.</returns>
    public static AgentInput Start(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var input = new AgentInput();
        new Thread(() =>
        {
            while (reader.ReadLine() is { } line)
            {
                input._lines.Enqueue(line);
            }

            input._closed = true;
        })
        {
            IsBackground = true,
        }.Start();
        return input;
    }

    /// <summary>Takes the next command, if one arrived.</summary>
    /// <param name="line">The command.</param>
    public bool TryTake(out string line)
    {
        if (_lines.TryDequeue(out var next))
        {
            line = next;
            return true;
        }

        line = string.Empty;
        return false;
    }
}
