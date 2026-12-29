using System.Diagnostics;
using System.Globalization;
using CryBits.Cli.Services;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Processes;

namespace CryBits.Cli.Mcp.Play;

/// <summary>A compiled game, a temporary database and a real development server program on a free local port.</summary>
public sealed class DevServer : IDisposable
{
    private readonly SemaphoreSlim _console = new(1, 1);
    private readonly string _program;
    private LocalServerProcess _server;

    private DevServer(string folder, string program, LocalServerProcess server)
    {
        Folder = folder;
        _program = program;
        _server = server;
    }

    /// <summary>The temporary folder holding the compiled game and the database.</summary>
    public string Folder { get; }

    /// <summary>The UDP port on this computer.</summary>
    public int Port => _server.Port;

    /// <summary>The development world seed the server was started with.</summary>
    public ulong Seed { get; private set; } = 1;

    /// <summary>The game project the server was built from.</summary>
    public string Game { get; private init; } = string.Empty;

    /// <summary>The revision that project was compiled as.</summary>
    public ContentRevision Revision { get; private init; }

    /// <summary>Whether the development tick loop is paused.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>The TLS login TCP port on this computer.</summary>
    public int LoginPort => _server.LoginPort;

    /// <summary>The generated pinned login certificate fingerprint from the server log, or empty until printed.</summary>
    public string Fingerprint => _server.Fingerprint;

    /// <summary>Whether the server program is still running.</summary>
    public bool IsRunning => _server.IsRunning;

    /// <summary>Compiles the sample game, builds the server and starts it.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running server.</returns>
    public static Task<DevServer> StartAsync(Repository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return StartAsync(repository, Path.Combine(repository.Root, "samples", "StarterGame"), cancellationToken);
    }

    /// <summary>Compiles the sample game, builds the server and starts it with a world seed.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="seed">The deterministic world seed.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="module">A module under the sample's <c>modules</c> folder to build and add, or empty for none.</param>
    /// <returns>The running server.</returns>
    public static Task<DevServer> StartAsync(
        Repository repository,
        ulong seed,
        CancellationToken cancellationToken,
        string module = ""
    )
    {
        ArgumentNullException.ThrowIfNull(repository);
        return StartAsync(
            repository,
            Path.Combine(repository.Root, "samples", "StarterGame"),
            seed,
            cancellationToken,
            module
        );
    }

    /// <summary>Compiles a game project, with its modules, builds the server and starts it.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="game">The game project folder. Its <c>modules/*.dll</c> run with full trust.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running server.</returns>
    public static Task<DevServer> StartAsync(Repository repository, string game, CancellationToken cancellationToken) =>
        StartAsync(repository, game, 1, cancellationToken);

    /// <summary>Compiles a game project with its modules and starts a development server with a world seed.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="game">The game project folder. Its <c>modules/*.dll</c> run with full trust.</param>
    /// <param name="seed">The deterministic world seed.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="module">A module under the game's <c>modules</c> folder to build and add, or empty for none.</param>
    /// <returns>The running server.</returns>
    public static async Task<DevServer> StartAsync(
        Repository repository,
        string game,
        ulong seed,
        CancellationToken cancellationToken,
        string module = ""
    )
    {
        var folder = Directory.CreateTempSubdirectory("crybits-mcp-").FullName;
        var revision = ContentRevision.New();
        if (module.Length == 0)
        {
            BuildGame(game, folder, revision);
        }
        else
        {
            var staging = Directory.CreateTempSubdirectory("crybits-mcp-module-").FullName;
            try
            {
                await StageModuleAsync(repository, game, module, staging, cancellationToken).ConfigureAwait(false);
                BuildGame(game, folder, revision, staging);
            }
            finally
            {
                DeleteStaging(staging);
            }
        }

        try
        {
            var program = await repository.BuildAsync("CryBits.Server.App", cancellationToken).ConfigureAwait(false);
            var server = await LocalServerProcess
                .StartAsync(Options(folder, program, seed), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return new DevServer(folder, program, server)
            {
                Seed = seed,
                Game = game,
                Revision = revision,
            };
        }
        catch
        {
            DeleteFolder(folder);
            throw;
        }
    }

    /// <summary>Reads the newest lines the server wrote.</summary>
    /// <param name="lines">How many.</param>
    /// <returns>The text.</returns>
    public string Log(int lines) => _server.Log(lines);

    /// <summary>Pauses the development tick loop.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The server's confirmation line.</returns>
    public async Task<string> PauseAsync(CancellationToken cancellationToken = default)
    {
        var line = Check(
            await SendConsoleAsync("pause", "Development server paused.", cancellationToken).ConfigureAwait(false)
        );
        IsPaused = true;
        return line;
    }

    /// <summary>Resumes the development tick loop.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The server's confirmation line.</returns>
    public async Task<string> ResumeAsync(CancellationToken cancellationToken = default)
    {
        var line = Check(
            await SendConsoleAsync("resume", "Development server resumed.", cancellationToken).ConfigureAwait(false)
        );
        IsPaused = false;
        return line;
    }

    /// <summary>Pauses if needed and runs exactly the requested number of ticks.</summary>
    /// <param name="ticks">The positive number of ticks.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The tick that ran last.</returns>
    public async Task<long> StepAsync(int ticks, CancellationToken cancellationToken = default)
    {
        if (ticks <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ticks), "The number of ticks must be positive.");
        }

        var line = Check(
            await SendConsoleAsync(
                    FormattableString.Invariant($"step {ticks}"),
                    "Development server stepped.",
                    cancellationToken
                )
                .ConfigureAwait(false)
        );
        var tick = line.LastIndexOf("tick=", StringComparison.Ordinal);
        if (
            tick < 0
            || !long.TryParse(
                line.AsSpan(tick + "tick=".Length).Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var value
            )
        )
        {
            throw new InvalidOperationException($"The server did not report its tick: {line}");
        }

        IsPaused = true;
        return value;
    }

    /// <summary>Runs one host administrative command on the server console and returns its answer line.</summary>
    /// <param name="command">The console command line.</param>
    /// <param name="expects">A marker the success answer contains, such as <c>role=</c>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The answer line, including an <c>error[...]</c> line when the command was refused.</returns>
    public Task<string> AdminAsync(string command, string expects, CancellationToken cancellationToken = default) =>
        SendConsoleAsync(command, expects, cancellationToken);

    /// <summary>Restarts the server process on the same compiled game and database with a new world seed.</summary>
    /// <param name="seed">The deterministic world seed.</param>
    /// <param name="cancellationToken">Cancels the restart.</param>
    /// <returns>The running server.</returns>
    public async Task RestartAsync(ulong seed, CancellationToken cancellationToken = default)
    {
        await _server.StopAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        _server.Dispose();
        _server = await LocalServerProcess
            .StartAsync(Options(Folder, _program, seed), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        Seed = seed;
        IsPaused = false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            _server.Kill();
            _server.Dispose();
        }
        finally
        {
            _console.Dispose();
            DeleteFolder(Folder);
        }
    }

    private static LocalServerOptions Options(string folder, string program, ulong seed) =>
        new()
        {
            Program = program,
            GameFolder = folder,
            Database = $"Data Source={Path.Combine(folder, "server.db")}",
            ExitOnEof = true,
            Development = true,
            Seed = seed,
            RecordPath = Path.Combine(folder, "recording.jsonl"),
            RequireFingerprint = true,
            ReadyTimeout = TimeSpan.FromSeconds(60),
        };

    private static string Check(string line) =>
        line.StartsWith("error[", StringComparison.Ordinal) ? throw new InvalidOperationException(line) : line;

    private async Task<string> SendConsoleAsync(string command, string expected, CancellationToken cancellationToken)
    {
        await _console.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var start = _server.OutputCount;
            await _server.WriteLineAsync(command, cancellationToken).ConfigureAwait(false);

            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < TimeSpan.FromSeconds(15))
            {
                foreach (var line in _server.LinesSince(start))
                {
                    if (
                        line.Contains(expected, StringComparison.Ordinal)
                        || line.StartsWith("error[", StringComparison.Ordinal)
                    )
                    {
                        return line;
                    }
                }

                if (!_server.IsRunning)
                {
                    throw new InvalidOperationException("The development server stopped before answering:\n" + Log(20));
                }

                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }

            throw new InvalidOperationException($"The development server did not answer '{command}'.\n{Log(20)}");
        }
        finally
        {
            _console.Release();
        }
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Windows reports a file that is in use, such as a loaded module, with either exception.
            // A temporary folder that is still locked is left to the system.
        }
    }

    // Windows keeps a module's assembly locked while this process has it loaded.
    private static void DeleteStaging(string staging)
    {
        try
        {
            Directory.Delete(staging, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The system clears its temporary folder.
        }
    }

    // What `crybits build --modules` takes: the module's assemblies and, beside them, its content.
    private static async Task StageModuleAsync(
        Repository repository,
        string game,
        string module,
        string staging,
        CancellationToken cancellationToken
    )
    {
        var modules = Path.Combine(game, ModuleFolder.Name);
        var source = Path.Combine(modules, module);
        string[] projects =
            Path.GetFileName(module) == module && Directory.Exists(source)
                ?
                [
                    .. Directory
                        .GetDirectories(source)
                        .SelectMany(static part => Directory.GetFiles(part, "*.csproj"))
                        .Order(StringComparer.Ordinal),
                ]
                : [];
        if (projects.Length == 0)
        {
            var known = Directory.Exists(modules) ? Directory.GetDirectories(modules).Select(Path.GetFileName) : [];
            throw new InvalidOperationException(
                $"There is no module '{module}'. The modules are: {string.Join(", ", known)}."
            );
        }

        // Its own output: the checkout's build of the same module may be loaded or being copied.
        var output = Path.Combine(repository.Root, "artifacts", "play-modules");
        foreach (var project in projects)
        {
            var assembly = await repository.BuildProjectAsync(project, output, cancellationToken).ConfigureAwait(false);
            File.Copy(assembly, Path.Combine(staging, Path.GetFileName(assembly)));
        }

        var content = Path.Combine(source, "content");
        if (!Directory.Exists(content))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(content, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(staging, Path.GetRelativePath(content, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }

    private static void BuildGame(string source, string output, ContentRevision revision, string? modules = null)
    {
        var result = new ContentBuildService().Build(
            source,
            ContentBuildService.DefaultAssetRoot(source),
            output,
            revision,
            modules
        );
        if (!result.Success)
        {
            throw new InvalidOperationException(
                "The game does not build:\n" + string.Join('\n', result.Diagnostics.Select(static d => d.Message))
            );
        }
    }
}
