using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;

namespace CryBits.Core.Processes;

/// <summary>One line a child process wrote to its standard output or standard error.</summary>
/// <param name="IsError">Whether the line came from standard error.</param>
/// <param name="Text">The line text.</param>
public readonly record struct ProcessOutputLine(bool IsError, string Text);

/// <summary>How to start one child process.</summary>
/// <param name="FileName">The executable to start.</param>
/// <param name="Arguments">The arguments, in order.</param>
/// <param name="WorkingDirectory">The working directory of the process.</param>
public sealed record ProcessSpec(string FileName, ImmutableArray<string> Arguments, string WorkingDirectory);

/// <summary>A child process that can be read, written to and stopped.</summary>
public interface IRunningProcess : IDisposable
{
    /// <summary>The operating system process id.</summary>
    int Id { get; }

    /// <summary>Whether the process has exited.</summary>
    bool HasExited { get; }

    /// <summary>The exit code when <see cref="HasExited"/> is <see langword="true"/>.</summary>
    int ExitCode { get; }

    /// <summary>Returns the output lines written since the previous call.</summary>
    /// <returns>The new lines, oldest first.</returns>
    IReadOnlyList<ProcessOutputLine> DrainOutput();

    /// <summary>Writes one line to standard input and flushes it.</summary>
    /// <param name="line">The line text.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task WriteLineAsync(string line, CancellationToken cancellationToken);

    /// <summary>Closes standard input, asking a process that watches it to stop.</summary>
    void CloseInput();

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

/// <summary>Starts child processes.</summary>
public interface IProcessRunner
{
    /// <summary>Starts one process.</summary>
    /// <param name="spec">What to start.</param>
    /// <returns>The running process.</returns>
    IRunningProcess Start(ProcessSpec spec);
}

/// <summary>The production process runner over <see cref="Process"/>.</summary>
public sealed class SystemProcessRunner : IProcessRunner
{
    /// <inheritdoc />
    public IRunningProcess Start(ProcessSpec spec)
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
        foreach (var argument in spec.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start)
            ?? throw new InvalidOperationException($"Could not start '{spec.FileName}'.");
        return new SystemProcess(process);
    }

    private sealed class SystemProcess : IRunningProcess
    {
        private const int MaximumLines = 10_000;
        private readonly Process _process;
        private readonly ConcurrentQueue<ProcessOutputLine> _output = new();

        public SystemProcess(Process process)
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

        public IReadOnlyList<ProcessOutputLine> DrainOutput()
        {
            var lines = new List<ProcessOutputLine>();
            while (_output.TryDequeue(out var line))
            {
                lines.Add(line);
            }

            return lines;
        }

        public async Task WriteLineAsync(string line, CancellationToken cancellationToken)
        {
            await _process.StandardInput.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        public void CloseInput()
        {
            try
            {
                _process.StandardInput.Close();
            }
            catch (Exception exception)
                when (exception is InvalidOperationException or IOException or ObjectDisposedException)
            {
                // The process already stopped or its input is closed.
            }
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

            _output.Enqueue(new ProcessOutputLine(isError, data));
            while (_output.Count > MaximumLines)
            {
                _output.TryDequeue(out _);
            }
        }
    }
}
