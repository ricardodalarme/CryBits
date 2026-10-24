using CryBits.Net.Abstractions;
using CryBits.Server.Observability;
using CryBits.Server.Sessions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Composition;

/// <summary>
/// Creates session actors with the production seams.
/// </summary>
/// <remarks>
/// The factory binds the channel's outbound adapter, the ordered drain steps, the entry gate, and the
/// metrics observer. It holds no per-session state.
/// </remarks>
public sealed class ServerSessionActorFactory : ISessionActorFactory
{
    private readonly IServerClock _clock;
    private readonly ISessionDrainSteps _drainSteps;
    private readonly ISessionCommandSink _commands;
    private readonly World.IWorldEntryGate _entryGate;
    private readonly Options.ServerOptions _options;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ServerMetrics _metrics;

    /// <summary>Creates the factory.</summary>
    /// <param name="clock">The monotonic clock.</param>
    /// <param name="drainSteps">The ordered drain sequence.</param>
    /// <param name="commands">The command-ingress sink W7-D consumes.</param>
    /// <param name="entryGate">The entry gate.</param>
    /// <param name="options">The server options.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="metrics">The server metrics.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public ServerSessionActorFactory(
        IServerClock clock,
        ISessionDrainSteps drainSteps,
        ISessionCommandSink commands,
        World.IWorldEntryGate entryGate,
        IOptions<Options.ServerOptions> options,
        ILoggerFactory loggerFactory,
        ServerMetrics metrics)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _drainSteps = drainSteps ?? throw new ArgumentNullException(nameof(drainSteps));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        _entryGate = entryGate ?? throw new ArgumentNullException(nameof(entryGate));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
    }

    /// <inheritdoc />
    public SessionActor Create(ISessionChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);

        var transport = new SessionChannelTransport(channel);

        var actor = new SessionActor(
            channel.Id,
            _clock,
            new SessionFrames(transport),
            _drainSteps,
            _commands,
            _entryGate,
            _options.SessionTimeouts,
            _options.SessionInboxCapacity,
            _loggerFactory.CreateLogger<SessionActor>(),
            _metrics,
            transport);

        _metrics.SessionAccepted();
        actor.Disconnected += OnDisconnected;
        return actor;
    }

    private void OnDisconnected(SessionActor actor, SessionCloseReason reason) => _metrics.SessionClosed();
}
