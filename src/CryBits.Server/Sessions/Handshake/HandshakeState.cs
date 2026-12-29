using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using CryBits.Server.Options;
using CryBits.Server.Saving;
using CryBits.Server.Zones;

namespace CryBits.Server.Sessions.Handshake;

/// <summary>The mutable state one session handshake carries between frames.</summary>
internal sealed class HandshakeState
{
    private readonly SessionTimeoutOptions _timeouts;
    private readonly ServerOptions _options;
    private readonly ContentHash _contractHash;
    private readonly ImmutableArray<string> _contractSummary;

    /// <summary>Creates the initial state for one accepted session.</summary>
    public HandshakeState(
        SessionId sessionId,
        IServerClock clock,
        SessionTimeoutOptions timeouts,
        ServerOptions options,
        IContentReadiness content,
        GameModel? game
    )
    {
        SessionId = sessionId;
        Clock = clock;
        Content = content;
        _timeouts = timeouts;
        _options = options;
        _contractHash = NetworkContract.HashFor(game ?? RpgShared.Model);
        _contractSummary = game is null
            ? NetworkContract.DevelopmentSummaryFor(RpgShared.Model)
            : NetworkContract.SummaryFor(game);
        InitialDeadline = NextDeadline(clock.NowMilliseconds, ServerHandshakeState.AwaitingClientHello);
        PinnedContent = content.Snapshot;
        Handshake = Build(PinnedContent, InitialDeadline);
    }

    /// <summary>The session identity.</summary>
    public SessionId SessionId { get; }

    /// <summary>The clock of the session.</summary>
    public IServerClock Clock { get; }

    /// <summary>The live content readiness source.</summary>
    public IContentReadiness Content { get; }

    /// <summary>The current protocol state machine.</summary>
    public ServerHandshake Handshake { get; private set; }

    /// <summary>The content pinned for the handshake.</summary>
    public ContentSnapshot? PinnedContent { get; private set; }

    /// <summary>The first handshake deadline.</summary>
    public long InitialDeadline { get; }

    /// <summary>The authenticated account, or empty before login.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The account access level published at login.</summary>
    public byte AccessLevel { get; set; }

    /// <summary>The selected character, or <see langword="null"/> before selection.</summary>
    public CharacterSpawnRequest? Selected { get; set; }

    /// <summary>Whether a selected staff character must confirm the extra login step.</summary>
    public bool StaffConfirmationPending { get; set; }

    /// <summary>Rebuilds the protocol state against newly published content before the first hello.</summary>
    public void RefreshContent()
    {
        var latest = Content.Snapshot;
        if (!ReferenceEquals(latest, PinnedContent))
        {
            PinnedContent = latest;
            Handshake = Build(latest, InitialDeadline);
        }
    }

    /// <summary>The deadline for the next wait after a step.</summary>
    public long NextDeadline(long now, ServerHandshakeState next)
    {
        var timeout = next switch
        {
            ServerHandshakeState.AwaitingClientHello => _timeouts.ConnectingMilliseconds,
            ServerHandshakeState.AwaitingAuthResult => _timeouts.AuthenticatingMilliseconds,
            ServerHandshakeState.AwaitingSelectCharacter => _timeouts.SelectingCharacterMilliseconds,
            ServerHandshakeState.AwaitingContentAck => _timeouts.LoadingContentMilliseconds,
            ServerHandshakeState.AwaitingZoneReady => _timeouts.EnteringZoneMilliseconds,
            _ => 0,
        };

        if (timeout <= 0)
        {
            return long.MaxValue;
        }

        var deadline = now + timeout;
        return deadline < now ? long.MaxValue : deadline;
    }

    private ServerHandshake Build(ContentSnapshot? content, long deadline)
    {
        var revision = content?.Revision.Value ?? Guid.Empty;
        // The protocol carries a manifest hash, while the content snapshot exposes no bundle hash today.
        // Derive a deterministic identity from the pinned revision and schema so the field is stable for
        // one pinned handshake; this fabricated value is recorded for the orchestrator as a follow-up.
        var manifestHash = content is null
            ? ContentHash.FromUtf8("crybits-content:none")
            : ContentHash.FromUtf8(
                "crybits-content:"
                    + revision.ToString("D", System.Globalization.CultureInfo.InvariantCulture)
                    + ":"
                    + content.SchemaVersion.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            );
        var assetCount = content is null ? 0u : (uint)content.Assets.Count;

        return new ServerHandshake(
            new ServerHandshakeOptions(
                ProtocolVersion.Current,
                _contractHash,
                SessionId.Value,
                (ushort)_options.TickRate,
                (ushort)_options.SnapshotRate,
                revision,
                manifestHash,
                assetCount,
                ServerTick: 0,
                Capabilities: (ulong)ProtocolCapabilities.Snapshots,
                RequiredCapabilities: (ulong)ProtocolCapabilities.Snapshots,
                Deadline: deadline,
                Contract: _contractSummary,
                ClockOffset: _options.ClockOffset
            )
        );
    }
}

/// <summary>The handshake outcomes shared by its parts.</summary>
internal static class HandshakeOutcomes
{
    /// <summary>A local rejection that must be sent before closing.</summary>
    public static SessionHandshakeOutcome Reject(ProtocolErrorCode code, string detail) =>
        new SessionHandshakeOutcome.Reject(new ProtocolRejection(code, detail));

    /// <summary>Maps a rejected or terminated handshake step to its outcome.</summary>
    public static SessionHandshakeOutcome ToRejectionOrTermination(in HandshakeStep step) =>
        step.Action switch
        {
            HandshakeAction.Reject => new SessionHandshakeOutcome.Reject(step.Error!.Value),
            HandshakeAction.Terminated => new SessionHandshakeOutcome.Terminate(SessionCloseReason.PeerProtocolError),
            _ => new SessionHandshakeOutcome.None(),
        };
}
