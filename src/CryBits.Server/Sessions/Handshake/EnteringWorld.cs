using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Networking.Errors;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Server.Saving;
using CryBits.Server.Zones;

namespace CryBits.Server.Sessions.Handshake;

/// <summary>Accepts the client's zone readiness and completes its entry into the world.</summary>
internal sealed class EnteringWorld
{
    private readonly IWorldRuntime _world;
    private readonly IWorldEntryGate _entryGate;

    /// <summary>Creates the world entry step.</summary>
    public EnteringWorld(IWorldRuntime world, IWorldEntryGate entryGate)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _entryGate = entryGate ?? throw new ArgumentNullException(nameof(entryGate));
    }

    /// <summary>
    /// The zone that runs the character's saved map, or the class start map when content no longer has it.
    /// </summary>
    /// <param name="selected">The selected character.</param>
    /// <param name="content">The pinned content, or <see langword="null"/>.</param>
    /// <returns>The entry zone.</returns>
    public static ZoneId EntryZone(CharacterSpawnRequest selected, ContentSnapshot? content)
    {
        ArgumentNullException.ThrowIfNull(selected);
        var state = selected.State;
        if (content is not null)
        {
            if (content.Maps.TryGet(state.Map, out var saved))
            {
                return saved.Definition.Zone;
            }

            if (
                content.Definitions.Classes.TryGet(state.ClassId, out var definition)
                && content.Maps.TryGet(definition.StartMap, out var start)
            )
            {
                return start.Definition.Zone;
            }
        }

        return state.Zone;
    }

    /// <summary>Handles one zone-ready message.</summary>
    public SessionHandshakeOutcome AcceptZoneReady(in ZoneReady ready, HandshakeState state)
    {
        var now = state.Clock.NowMilliseconds;

        if (state.Handshake.State != ServerHandshakeState.AwaitingZoneReady)
        {
            var invalid = state.Handshake.AcceptZoneReady(in ready, now);
            return HandshakeOutcomes.ToRejectionOrTermination(in invalid);
        }

        if (ready.ZoneId == Guid.Empty)
        {
            return HandshakeOutcomes.Reject(ProtocolErrorCode.BadFrame, "ZoneReady did not name a zone.");
        }

        var selected = state.Selected;
        if (selected is null)
        {
            state.Handshake.Close();
            return HandshakeOutcomes.Reject(
                ProtocolErrorCode.InvalidState,
                "ZoneReady arrived before a character was selected."
            );
        }

        // The client never chooses the zone: the selected character's saved map decides it. Naming another
        // ready zone must not move the character there or admit a session the character has no place in.
        var zone = new ZoneId(ready.ZoneId);
        var expected = EntryZone(selected, state.PinnedContent ?? state.Content.Snapshot);
        if (zone != expected)
        {
            state.Handshake.Close();
            return HandshakeOutcomes.Reject(
                ProtocolErrorCode.InvalidState,
                "ZoneReady named a zone other than the character's entry zone."
            );
        }

        if (!_entryGate.CanEnter(expected) || state.Content.Snapshot is null)
        {
            state.Handshake.Close();
            return new SessionHandshakeOutcome.LocalClose(SessionCloseReason.NotReady);
        }

        var step = state.Handshake.AcceptZoneReady(in ready, now);
        return step.Action switch
        {
            HandshakeAction.Completed => Complete(expected, state),
            HandshakeAction.Reject => new SessionHandshakeOutcome.Reject(step.Error!.Value),
            HandshakeAction.Terminated => new SessionHandshakeOutcome.Terminate(SessionCloseReason.PeerProtocolError),
            _ => HandshakeOutcomes.Reject(
                ProtocolErrorCode.Internal,
                "The handshake machine did not accept the zone readiness."
            ),
        };
    }

    private SessionHandshakeOutcome Complete(ZoneId zone, HandshakeState state)
    {
        var selected = state.Selected;
        if (selected is null)
        {
            state.Handshake.Close();
            return HandshakeOutcomes.Reject(
                ProtocolErrorCode.InvalidState,
                "ZoneReady arrived before a character was selected."
            );
        }

        var pinned = state.PinnedContent;
        var live = state.Content.Snapshot;
        if (pinned is null || live is null || live.Revision != pinned.Revision)
        {
            state.Handshake.Close();
            return HandshakeOutcomes.Reject(
                ProtocolErrorCode.ContentMismatch,
                "Live content changed while the handshake was in progress; open a new session."
            );
        }

        if (_world.FindZone(zone) is null)
        {
            state.Handshake.Close();
            return new SessionHandshakeOutcome.LocalClose(SessionCloseReason.NotReady);
        }

        return new SessionHandshakeOutcome.Completed(selected, zone, pinned);
    }
}
