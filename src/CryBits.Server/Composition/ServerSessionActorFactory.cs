using CryBits.Networking.Abstractions;
using CryBits.Contracts.Modules;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Admin;
using CryBits.Server.Observability;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.World;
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
    private readonly IAuthenticationService _authentication;
    private readonly ICharacterService _characters;
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly ICharacterSpawnRequestSink _spawnRequests;
    private readonly Options.ServerOptions _options;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ServerMetrics _metrics;
    private readonly IRegistrationService? _registration;
    private readonly Func<IAccountRecoveryService?> _recovery;
    private readonly CharacterClaims? _claims;
    private readonly GameModel? _game;
    private readonly AccountSessionGate _accountGate;
    private readonly Func<IAdminService?> _admin;
    private readonly IBanService? _bans;
    private readonly IPersistenceStoreFactory? _stores;

    /// <summary>Creates the factory.</summary>
    /// <param name="clock">The monotonic clock.</param>
    /// <param name="drainSteps">The ordered drain sequence.</param>
    /// <param name="commands">The command-ingress sink W7-D consumes.</param>
    /// <param name="entryGate">The entry gate.</param>
    /// <param name="authentication">The off-tick authentication service.</param>
    /// <param name="characters">The off-tick character lifecycle service.</param>
    /// <param name="world">The zone runtime the handshake enters.</param>
    /// <param name="content">The live content readiness source.</param>
    /// <param name="spawnRequests">The tick-boundary character spawn sink.</param>
    /// <param name="options">The server options.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="metrics">The server metrics.</param>
    /// <param name="registration">The account creation service, or <see langword="null"/> to refuse sign-up.</param>
    /// <param name="claims">The registry that keeps a character to one session.</param>
    /// <param name="game">The frozen game model whose module contract the handshake compares, or <see langword="null"/>.</param>
    /// <param name="recovery">
    /// Resolves the account recovery service when a session is created. A delegate breaks the construction
    /// cycle between the session manager, this factory and the recovery service, which ends sessions.
    /// </param>
    /// <param name="accountGate">
    /// The gate shared with the session manager that serializes identity publication against credential
    /// changes, or <see langword="null"/> to create a private gate.
    /// </param>
    /// <param name="admin">
    /// Resolves the administrative command service when a session is created, or <see langword="null"/> when
    /// in-game administration is unavailable.
    /// </param>
    /// <param name="bans">The persistent ban checker, or <see langword="null"/> when bans are not enforced.</param>
    /// <param name="stores">The persistence seam used to validate connect-token claims, or <see langword="null"/> in tests.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public ServerSessionActorFactory(
        IServerClock clock,
        ISessionDrainSteps drainSteps,
        ISessionCommandSink commands,
        World.IWorldEntryGate entryGate,
        IAuthenticationService authentication,
        ICharacterService characters,
        IWorldRuntime world,
        IContentReadiness content,
        ICharacterSpawnRequestSink spawnRequests,
        IOptions<Options.ServerOptions> options,
        ILoggerFactory loggerFactory,
        ServerMetrics metrics,
        IRegistrationService? registration = null,
        CharacterClaims? claims = null,
        GameModel? game = null,
        Func<IAccountRecoveryService?>? recovery = null,
        AccountSessionGate? accountGate = null,
        Func<IAdminService?>? admin = null,
        IBanService? bans = null,
        IPersistenceStoreFactory? stores = null)
    {
        _admin = admin ?? (static () => null);
        _bans = bans;
        _stores = stores;
        _claims = claims;
        _game = game;
        _registration = registration;
        _recovery = recovery ?? (static () => null);
        _accountGate = accountGate ?? new AccountSessionGate();
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _drainSteps = drainSteps ?? throw new ArgumentNullException(nameof(drainSteps));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        _entryGate = entryGate ?? throw new ArgumentNullException(nameof(entryGate));
        _authentication = authentication ?? throw new ArgumentNullException(nameof(authentication));
        _characters = characters ?? throw new ArgumentNullException(nameof(characters));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _spawnRequests = spawnRequests ?? throw new ArgumentNullException(nameof(spawnRequests));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
    }

    /// <inheritdoc />
    public SessionActor Create(ISessionChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);

        var transport = new SessionChannelTransport(channel);
        var handshake = new SessionHandshakePipeline(
            channel.Id,
            _clock,
            _options.SessionTimeouts,
            _options,
            _authentication,
            _characters,
            _world,
            _entryGate,
            _content,
            _loggerFactory.CreateLogger<SessionHandshakePipeline>(),
            _registration,
            _claims,
            AttemptLimiter.AddressKey(channel.RemoteAddress),
            _game,
            _recovery(),
            _bans,
            channel.SecureClaims,
            _stores);

        var remoteAddress = AttemptLimiter.AddressKey(channel.RemoteAddress);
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
            transport,
            handshake,
            _spawnRequests,
            _accountGate,
            remoteAddress,
            _admin());

        _metrics.SessionAccepted();
        actor.Disconnected += OnDisconnected;
        return actor;
    }

    private void OnDisconnected(SessionActor actor, SessionCloseReason reason) => _metrics.SessionClosed();
}
