using CryBits.Core.Results;
using CryBits.Server.Admin;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CryBits.Server.App;

/// <summary>Settings for the server console loop.</summary>
/// <param name="ExitOnEof">
/// Whether closing standard input asks the host to stop gracefully, as a local single-player server does.
/// </param>
public sealed record ServerConsoleOptions(bool ExitOnEof = false);

/// <summary>
/// Reads administrative commands from the server process console.
/// </summary>
/// <remarks>
/// The console is the local operator's administration seam: commands run as the host requester, so the
/// role policy always allows them, and every attempt is audited. The loop never touches the tick thread;
/// mutating commands act through <see cref="IAdminService"/>.
/// </remarks>
public sealed class ServerConsole : BackgroundService
{
    private readonly IAdminService _admin;
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly IHostApplicationLifetime? _lifetime;
    private readonly bool _exitOnEof;

    /// <summary>Creates the console service for tests.</summary>
    /// <param name="admin">The administrative command service.</param>
    /// <param name="input">The input reader, or <see langword="null"/> for the process standard input.</param>
    /// <param name="output">The output writer, or <see langword="null"/> for the process standard output.</param>
    /// <exception cref="ArgumentNullException"><paramref name="admin"/> is <see langword="null"/>.</exception>
    public ServerConsole(
        IAdminService admin,
        TextReader? input = null,
        TextWriter? output = null)
    {
        _admin = admin ?? throw new ArgumentNullException(nameof(admin));
        _input = input ?? Console.In;
        _output = output ?? Console.Out;
    }

    /// <summary>Creates the console service from the host services.</summary>
    /// <param name="admin">The administrative command service.</param>
    /// <param name="options">The console settings.</param>
    /// <param name="lifetime">The host lifetime to stop when standard input closes.</param>
    public ServerConsole(
        IAdminService admin,
        ServerConsoleOptions options,
        IHostApplicationLifetime lifetime)
        : this(admin, input: null, output: null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
        _exitOnEof = options.ExitOnEof;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // Console.In reads synchronously even through ReadLineAsync, which would hold up start and stop.
            Task<string?> read = Task.Run(_input.ReadLine, CancellationToken.None);
            Task completed = await Task.WhenAny(read, Task.Delay(Timeout.Infinite, stoppingToken))
                .ConfigureAwait(false);
            if (completed != read)
            {
                // A console read cannot always be cancelled by its token; stop without waiting on it so
                // the host keeps its shutdown budget.
                return;
            }

            string? line;
            try
            {
                line = await read.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (line is null)
            {
                if (_exitOnEof)
                {
                    _lifetime?.StopApplication();
                }

                return;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            AdminCommand command = AdminConsoleParser.Parse(line);
            Result<AdminCommandResult> result = await _admin.ExecuteAsync(command, stoppingToken).ConfigureAwait(false);
            await _output.WriteLineAsync(Format(result).AsMemory(), stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>Formats one command result for an operator line.</summary>
    /// <param name="result">The execution result.</param>
    /// <returns>A single-line summary.</returns>
    public static string Format(Result<AdminCommandResult> result)
    {
        if (result.IsFailure)
        {
            return "error[" + result.Error.Code + "]: " + result.Error.Message;
        }

        var values = result.Value.Values.Count == 0
            ? string.Empty
            : " " + string.Join(
                ' ',
                result.Value.Values.Select(static pair => pair.Key + "=" + pair.Value));
        return result.Value.Message + values;
    }
}
