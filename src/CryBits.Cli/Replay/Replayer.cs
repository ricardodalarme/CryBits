using System.Globalization;
using System.Net;
using System.Net.Sockets;
using CryBits.Cli.Mcp;
using CryBits.Cli.Mcp.Play;
using CryBits.Cli.Services;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Operations;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Setup;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CryBits.Cli.Replay;

/// <summary>What playing a recording again showed.</summary>
/// <param name="DivergedAt">The first recorded hash that did not come out again, or <see langword="null"/>.</param>
/// <param name="HashesCompared">How many recorded hashes were compared.</param>
/// <param name="ContentChanged">Whether the game compiles differently than when it was recorded.</param>
/// <param name="FailedChecks">The checks that do not hold, each with what the player observed.</param>
public sealed record ReplayResult(
    long? DivergedAt,
    int HashesCompared,
    bool ContentChanged,
    IReadOnlyList<string> FailedChecks
)
{
    /// <inheritdoc />
    public override string ToString()
    {
        var hashes = DivergedAt is { } tick
            ? $"the state differs from the recording at tick {tick}"
                + (ContentChanged ? " (the content changed too)" : "")
            : $"{HashesCompared} state hashes match";
        var checks = FailedChecks.Count == 0 ? "every check holds" : "FAILED:\n" + string.Join('\n', FailedChecks);
        return $"{hashes}; {checks}";
    }
}

/// <summary>
/// Runs a real server in this process, one tick at a time, and gives it the recorded inputs: characters enter
/// with their recorded state and their command frames arrive on the recorded ticks.
/// </summary>
public static class Replayer
{
    // Clients must keep reading while the server runs, or it starts treating them as slow.
    private const int TicksPerPump = 5;

    /// <summary>Plays a recording.</summary>
    /// <param name="repository">The engine checkout.</param>
    /// <param name="recording">The recording.</param>
    /// <param name="cancellationToken">Cancels the replay.</param>
    public static async Task<ReplayResult> RunAsync(
        Repository repository,
        Recording recording,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(recording);
        var folder = Directory.CreateTempSubdirectory("crybits-replay-");
        try
        {
            var source = Path.Combine(repository.Root, recording.Game);
            var built = new ContentBuildService().Build(
                source,
                ContentBuildService.DefaultAssetRoot(source),
                folder.FullName,
                new ContentRevision(recording.Revision)
            );
            if (!built.Success)
            {
                throw new InvalidOperationException(
                    "The game does not build:\n" + string.Join('\n', built.Diagnostics.Select(static d => d.Message))
                );
            }

            return await PlayAsync(repository, recording, folder.FullName, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static async Task<ReplayResult> PlayAsync(
        Repository repository,
        Recording recording,
        string folder,
        CancellationToken cancellationToken
    )
    {
        var loginPort = FreeTcpPort();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Server:ConnectionString"] = "Data Source=" + Path.Combine(folder, "server.db") + ";Pooling=False",
                    ["Server:Game"] = folder,
                    ["Server:Development"] = "true",
                    ["Server:ZoneWorldSeed"] = recording.Seed.ToString(CultureInfo.InvariantCulture),
                    ["Server:PasswordHashing:MemorySizeKb"] = "8",
                    ["Server:PasswordHashing:Iterations"] = "1",
                    ["Server:PasswordHashing:Parallelism"] = "1",
                    ["Server:Network:LoginHost"] = "127.0.0.1",
                    ["Server:Network:LoginPort"] = loginPort.ToString(CultureInfo.InvariantCulture),
                    ["Server:Network:LoginTls:DataDirectory"] = Path.Combine(folder, "server-data"),
                }
            )
            .Build();
        var ports = new ReplayPorts();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IServerTransportFactory>(sp =>
        {
            ports.Authority = sp.GetRequiredService<ConnectTokenAuthority>();
            return ports;
        });
        services.AddSingleton<ISessionCommandSink>(ports);
        services.AddCryBitsServer(configuration);
        await using var provider = services.BuildServiceProvider();
        await PersistenceBootstrapper
            .CreateIfMissingAsync(provider.GetRequiredService<IOptions<ServerOptions>>().Value, cancellationToken)
            .ConfigureAwait(false);
        // Held before the first tick, so the replay sees the recorded day and not today's.
        if (recording.Events.OfType<RecordedDay>().FirstOrDefault() is { } first)
        {
            provider.GetRequiredService<UtcGameDay>().Hold(first.Day);
        }

        provider.GetRequiredService<TickLoop>().RestoreRecordedStates(recording.Events);

        var runtime = provider.GetRequiredService<ServerRuntime>();
        // Asked to pause before it starts, so a busy computer cannot run it past the first recorded tick.
        var paused = provider.GetRequiredService<TickLoop>().PauseAsync(cancellationToken);
        await runtime.StartAsync(cancellationToken).ConfigureAwait(false);
        await paused.ConfigureAwait(false);
        await using var seen = new PlaySession(repository);
        try
        {
            var run = new Run(provider, ports, loginPort, seen, recording, folder, cancellationToken);
            return await run.PlayAsync().ConfigureAwait(false);
        }
        finally
        {
            await seen.StopAsync().ConfigureAwait(false);
            await runtime.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static int FreeTcpPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    private sealed class Run(
        IServiceProvider provider,
        ReplayPorts ports,
        int loginPort,
        PlaySession seen,
        Recording recording,
        string folder,
        CancellationToken cancellationToken
    )
    {
        private readonly TickLoop _host = provider.GetRequiredService<TickLoop>();
        private readonly Dictionary<Guid, string> _players = [];
        private readonly Dictionary<Guid, string> _accounts = [];
        private readonly HashSet<Guid> _characters = [];

        public async Task<ReplayResult> PlayAsync()
        {
            await _host.PauseAsync(cancellationToken).ConfigureAwait(false);
            long? diverged = null;
            var compared = 0;
            foreach (var tick in recording.Events.GroupBy(static e => e.Tick))
            {
                var before = tick.Key - 1 - _host.LastTick.Value;
                if (before < 0 && tick.Any(static e => e is not (RecordedHash or RecordedDay or RecordedState)))
                {
                    throw new InvalidOperationException(
                        $"The replay server was already past tick {tick.Key} before it could be paused."
                    );
                }

                await StepAsync(before).ConfigureAwait(false);
                var joining = new List<(RecordedJoin Join, Task<Player> Player)>();
                foreach (var happened in tick)
                {
                    switch (happened)
                    {
                        case RecordedJoin join:
                            joining.Add((join, await JoinAsync(join).ConfigureAwait(false)));
                            break;
                        case RecordedLeave leave:
                            await LeaveAsync(leave).ConfigureAwait(false);
                            break;
                        case RecordedDay changed:
                            provider.GetRequiredService<UtcGameDay>().Hold(changed.Day);
                            break;
                        case RecordedCommand command:
                            Enqueue(command);
                            break;
                    }
                }

                await StepAsync(tick.Key - _host.LastTick.Value).ConfigureAwait(false);
                foreach (var (join, player) in joining)
                {
                    seen.Adopt(await player.ConfigureAwait(false));
                    _players[join.Session] = join.Name;
                }

                // A hash from before the pause cannot be reached again.
                if (tick.OfType<RecordedHash>().LastOrDefault() is { } hash && _host.LastTick.Value == hash.Tick)
                {
                    compared++;
                    if (diverged is null && _host.RecordedStateHash() != hash.Value)
                    {
                        diverged = hash.Tick;
                    }
                }
            }

            // Let the last snapshots reach the clients before asking what they see.
            for (var pump = 0; pump < 20; pump++)
            {
                seen.Pump();
                await Task.Delay(15, cancellationToken).ConfigureAwait(false);
            }

            return new ReplayResult(
                diverged,
                compared,
                Recording.HashContent(folder) != recording.Content,
                [.. recording.Checks.Select(Check).OfType<string>()]
            );
        }

        private async Task StepAsync(long ticks)
        {
            while (ticks > 0)
            {
                var chunk = (int)Math.Min(ticks, TicksPerPump);
                await _host.StepAsync(chunk, cancellationToken).ConfigureAwait(false);
                ticks -= chunk;
                seen.Pump();
                await Task.Yield();
            }
        }

        // The spawn is a request the next tick serves, so this returns once the request waits for that tick.
        private async Task<Task<Player>> JoinAsync(RecordedJoin join)
        {
            var known = _accounts.TryGetValue(join.Account, out var owner);
            owner ??= join.Name;
            _accounts[join.Account] = owner;
            await SeedAsync(join, owner, createAccount: !known).ConfigureAwait(false);
            var spawns = provider.GetRequiredService<CharacterSpawnQueue>();
            var waiting = spawns.Count;
            ports.NextSessions.Enqueue(new SessionId(join.Session));
            var player = Player.JoinAsync(
                join.Name,
                "agent_" + owner.ToLowerInvariant(),
                ports.Address.Port,
                folder,
                register: false,
                cancellationToken,
                loginPort: loginPort
            );
            await WaitAsync(() => player.IsFaulted || spawns.Count > waiting, $"{join.Name} to ask to enter")
                .ConfigureAwait(false);
            if (player.IsFaulted)
            {
                await player.ConfigureAwait(false);
            }

            return player;
        }

        private async Task SeedAsync(RecordedJoin join, string owner, bool createAccount)
        {
            if (_characters.Contains(join.Character))
            {
                return;
            }

            var state = CharacterStateJson.TryDeserialize(join.State) is { IsSuccess: true } read
                ? read.Value
                : throw new InvalidOperationException($"The recorded state of {join.Name} can no longer be read.");
            var factory = provider.GetRequiredService<IPersistenceStoreFactory>();
            await using var scope = await factory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            var now = TimeProvider.System.GetUtcNow();
            if (createAccount)
            {
                var hasher = provider.GetRequiredService<IPasswordHasher>();
                var username = "agent_" + owner.ToLowerInvariant();
                var account = new AccountRecord(
                    join.Account,
                    NameRules.Normalize(username),
                    username,
                    await hasher.HashAsync(Player.Password, cancellationToken).ConfigureAwait(false),
                    hasher.Scheme,
                    Access: 0,
                    Status: 0,
                    Version: 0,
                    now,
                    now
                );
                var stored = await scope.Accounts.CreateAsync(account, cancellationToken).ConfigureAwait(false);
                if (stored.IsFailure)
                {
                    throw new InvalidOperationException(
                        $"Could not create the account of {join.Name}: {stored.Error.Message}"
                    );
                }
            }

            var character = new CharacterRecord(
                join.Character,
                join.Account,
                NameRules.Normalize(join.Name),
                join.Name,
                state.ClassId,
                state,
                new ContentRevision(recording.Revision),
                Version: 0,
                now,
                now,
                LastSeenAt: null
            );
            var saved = await scope.Characters.CreateAsync(character, cancellationToken).ConfigureAwait(false);
            if (saved.IsFailure)
            {
                throw new InvalidOperationException($"Could not restore {join.Name}: {saved.Error.Message}");
            }

            _characters.Add(join.Character);
        }

        private async Task LeaveAsync(RecordedLeave leave)
        {
            if (!_players.Remove(leave.Session, out var name))
            {
                return;
            }

            await seen.LeaveAsync(name).ConfigureAwait(false);
            var sessions = provider.GetRequiredService<ISessionManager>();
            var id = new SessionId(leave.Session);
            await WaitAsync(() => !sessions.TryGet(id, out var actor) || actor.HasDisconnected, $"{name} to disconnect")
                .ConfigureAwait(false);
        }

        private void Enqueue(RecordedCommand command)
        {
            var queue = provider.GetRequiredService<SessionCommandQueue>();
            var frame = new SessionCommand(
                new SessionId(command.Session),
                (ChannelKind)command.Channel,
                command.Sequence,
                command.Payload
            );
            if (!queue.TryEnqueue(frame))
            {
                throw new InvalidOperationException($"The server's command queue is full at tick {command.Tick}.");
            }
        }

        private async Task WaitAsync(Func<bool> done, string what)
        {
            if (!await PlaySession.UntilAsync(done, 15, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"The replay waited too long for {what}.");
            }
        }

        private string? Check(string check)
        {
            var (name, has, text) = Parse(check);
            if (!_players.ContainsValue(name))
            {
                return $"{check}: {name} is not playing at the end";
            }

            var player = seen.Find(name);
            var observed = seen.With(() =>
            {
                player.Reported = 0;
                return seen.Observe(player);
            });
            return observed.Contains(text, StringComparison.OrdinalIgnoreCase) == has
                ? null
                : $"{check}: {name} observes\n{observed}";
        }
    }

    /// <summary>Reads <c>Name has text</c> or <c>Name lacks text</c>.</summary>
    /// <param name="check">The check.</param>
    /// <returns>The player, whether the text must be there, and the text.</returns>
    public static (string Player, bool Has, string Text) Parse(string check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var parts = check.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        return parts is [var name, var verb and ("has" or "lacks"), var text]
            ? (name, verb == "has", text)
            : throw new InvalidOperationException($"A check is 'Name has text' or 'Name lacks text', not '{check}'.");
    }
}
