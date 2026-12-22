using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;

namespace CryBits.Editor.Services.Play;

/// <summary>One line a play process wrote to its standard output or standard error.</summary>
/// <param name="IsError">Whether the line came from standard error.</param>
/// <param name="Text">The line text.</param>
public readonly record struct PlayOutputLine(bool IsError, string Text);

/// <summary>How to start one external program for the Play button.</summary>
/// <param name="FileName">The executable to start.</param>
/// <param name="Arguments">The arguments, in order.</param>
/// <param name="WorkingDirectory">The working directory of the process.</param>
public sealed record PlayProcessSpec(
    string FileName,
    ImmutableArray<string> Arguments,
    string WorkingDirectory)
{
    /// <summary>Environment variables added to the process environment.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = ImmutableDictionary<string, string>.Empty;
}

/// <summary>A process the Play button started and can stop again.</summary>
public interface IPlayProcess : IDisposable
{
    /// <summary>The operating system process id.</summary>
    int Id { get; }

    /// <summary>Whether the process has exited.</summary>
    bool HasExited { get; }

    /// <summary>The exit code when <see cref="HasExited"/> is <see langword="true"/>.</summary>
    int ExitCode { get; }

    /// <summary>Returns the output lines written since the previous call.</summary>
    /// <returns>The new lines, oldest first.</returns>
    IReadOnlyList<PlayOutputLine> DrainOutput();

    /// <summary>Waits until the process exits.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The process exit code.</returns>
    Task<int> WaitForExitAsync(CancellationToken cancellationToken);

    /// <summary>Stops the process and every process it started.</summary>
    void Kill();

    /// <summary>Waits for the process to exit for a bounded time.</summary>
    /// <param name="milliseconds">How long to wait.</param>
    /// <returns><see langword="true"/> when the process exited within the time.</returns>
    bool WaitForExit(int milliseconds);
}

/// <summary>Starts external programs for the Play button.</summary>
public interface IPlayProcessRunner
{
    /// <summary>Starts one program.</summary>
    /// <param name="spec">What to start.</param>
    /// <returns>The running process.</returns>
    IPlayProcess Start(PlayProcessSpec spec);
}

/// <summary>The production process runner over <see cref="Process"/>.</summary>
public sealed class SystemPlayProcessRunner : IPlayProcessRunner
{
    /// <inheritdoc />
    public IPlayProcess Start(PlayProcessSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var start = new ProcessStartInfo(spec.FileName)
        {
            WorkingDirectory = spec.WorkingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in spec.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var pair in spec.Environment)
        {
            start.Environment[pair.Key] = pair.Value;
        }

        Process process = Process.Start(start)
            ?? throw new InvalidOperationException($"Could not start '{spec.FileName}'.");
        return new SystemPlayProcess(process);
    }

    private sealed class SystemPlayProcess : IPlayProcess
    {
        private const int MaximumLines = 500;
        private readonly Process _process;
        private readonly ConcurrentQueue<PlayOutputLine> _output = new();

        public SystemPlayProcess(Process process)
        {
            _process = process;
            Id = process.Id;
            process.OutputDataReceived += (_, line) => Keep(line.Data, isError: false);
            process.ErrorDataReceived += (_, line) => Keep(line.Data, isError: true);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        public int Id { get; }

        public bool HasExited
        {
            get
            {
                try
                {
                    return _process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public int ExitCode
        {
            get
            {
                try
                {
                    return HasExited ? _process.ExitCode : 0;
                }
                catch (InvalidOperationException)
                {
                    return 0;
                }
            }
        }

        public IReadOnlyList<PlayOutputLine> DrainOutput()
        {
            var lines = new List<PlayOutputLine>();
            while (_output.TryDequeue(out PlayOutputLine line))
            {
                lines.Add(line);
            }

            return lines;
        }

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await _process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return ExitCode;
        }

        public void Kill()
        {
            try
            {
                if (!HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // The process exited between the check and the kill.
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // The process cannot be killed; there is nothing else to try.
            }
        }

        public bool WaitForExit(int milliseconds)
        {
            try
            {
                return _process.WaitForExit(milliseconds);
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        public void Dispose()
        {
            try
            {
                _process.Dispose();
            }
            catch (InvalidOperationException)
            {
                // Already disposed.
            }
        }

        private void Keep(string? data, bool isError)
        {
            if (data is null)
            {
                return;
            }

            _output.Enqueue(new PlayOutputLine(isError, data));
            while (_output.Count > MaximumLines)
            {
                _output.TryDequeue(out _);
            }
        }
    }
}
