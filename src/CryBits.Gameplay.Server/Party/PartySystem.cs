using CryBits.Contracts.Modules;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Party;

/// <summary>
/// The global-domain system that applies party commands to the party registry.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.GlobalDomain"/>, after the ground-item and NPC-spawn systems,
/// so a pickup, drop, or spawn of the same tick is settled before a membership decision reads the world. It
/// owns no party state of its own: every roster, invite, and presence decision lives in
/// <see cref="PartyRegistry"/>, which is cross-zone and keyed by <see cref="EntityKey"/>. The system only
/// translates zone-local command handles into durable identities and maps a
/// <see cref="PartyFailure"/> onto a stable <see cref="CommandRejectionReason"/>.
/// </para>
/// <para>
/// Membership changes reach clients through exactly one path: the registry's
/// <see cref="PartyRegistry.PendingChanges"/> ring, which the world coordinator drains every tick and routes
/// to the zone that hosts each member. The system deliberately emits no
/// <see cref="CryBits.Gameplay.Shared.Party.PartyChangedEvent"/> of its own, because a second,
/// partial event source would disagree with the drained facts for every member that is not the command
/// actor. Only command rejections are emitted here.
/// </para>
/// <para>
/// The system writes no component. Membership is a domain aggregate, not an ECS component, so there is no
/// component contract to declare and no party write that could race another zone system.
/// </para>
/// <para>
/// Presence is fed by the connection lifecycle, not by this system: the coordinator calls
/// <see cref="PartyRegistry.SetOnline"/> when a character attaches and
/// <see cref="PartyRegistry.SetOffline"/> when it disconnects. The system only refreshes the acting
/// members of the commands it processes, so a reconnect that is already accepting invites is never
/// treated as offline. Kick, disband, and leader change are coordinator/admin operations on the registry;
/// the frozen W3-B command set carries only invite, accept, and leave.
/// </para>
/// </remarks>
[System(
    Name = "rpg.party",
    Phase = SystemPhase.GlobalDomain,
    Reads = [
        typeof(PlayerProfile),
        typeof(Position),
        typeof(VitalPools),
        typeof(ZoneTransfer),
    ],
    Writes = [],
    RunsAfter = ["rpg.ground_items", "rpg.npc_spawn"],
    Cadence = 1)]
public sealed class PartySystem : ISystem
{
    private readonly PartyRegistry _registry;

    /// <summary>Initializes the party system.</summary>
    /// <param name="registry">
    /// The world coordinator's party registry. The composition root must pass the same instance to the
    /// experience split and to the connection lifecycle.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is <see langword="null"/>.</exception>
    public PartySystem(PartyRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <summary>Gets the registry this system drives.</summary>
    public PartyRegistry Registry => _registry;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var tick = context.Tick.Tick;
        _registry.Advance(tick);

        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var invites = commands.Get<PlayerCommand<InviteToParty>>();
        for (var index = 0; index < invites.Length; index++)
        {
            Invite(context, invites[index], tick);
        }

        var accepts = commands.Get<PlayerCommand<AcceptParty>>();
        for (var index = 0; index < accepts.Length; index++)
        {
            Accept(context, accepts[index], tick);
        }

        var leaves = commands.Get<PlayerCommand<LeaveParty>>();
        for (var index = 0; index < leaves.Length; index++)
        {
            Leave(context, leaves[index], tick);
        }
    }

    /// <summary>Applies one invite request.</summary>
    private void Invite(in SystemContext context, in PlayerCommand<InviteToParty> command, Tick tick)
    {
        var world = context.World;

        if (!TryResolvePlayer(context, command.Actor, out var actorKey, out var reason)
            || !TryResolvePlayer(context, command.Command.Target, out var targetKey, out reason))
        {
            Reject(context, command.Actor, command.Sequence, reason, tick);
            return;
        }

        _registry.SetOnline(actorKey);
        _registry.SetOnline(targetKey);

        if (!_registry.TryInvite(tick, actorKey, targetKey, out var failure))
        {
            Reject(context, command.Actor, command.Sequence, Map(failure), tick);
        }
    }

    /// <summary>Applies one accept request.</summary>
    private void Accept(in SystemContext context, in PlayerCommand<AcceptParty> command, Tick tick)
    {
        if (!TryResolvePlayer(context, command.Actor, out var actorKey, out var reason)
            || !TryResolvePlayer(context, command.Command.Leader, out var leaderKey, out reason))
        {
            Reject(context, command.Actor, command.Sequence, reason, tick);
            return;
        }

        _registry.SetOnline(actorKey);
        _registry.SetOnline(leaderKey);

        if (!_registry.TryAccept(tick, leaderKey, actorKey, out var failure))
        {
            Reject(context, command.Actor, command.Sequence, Map(failure), tick);
        }
    }

    /// <summary>Applies one leave request.</summary>
    private void Leave(in SystemContext context, in PlayerCommand<LeaveParty> command, Tick tick)
    {
        if (!TryResolvePlayer(context, command.Actor, out var actorKey, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason, tick);
            return;
        }

        if (!_registry.TryLeave(tick, actorKey, out var failure))
        {
            // A leave from a player with no party is how an invited player declines without a new command
            // shaped for one transition. The registry removes the invitation only when one is outstanding;
            // its own failure is mapped instead of being discarded behind the leave's NotInParty.
            if (failure == PartyFailure.NotInParty)
            {
                if (_registry.TryDecline(tick, actorKey, out var declineFailure))
                {
                    return;
                }

                Reject(context, command.Actor, command.Sequence, Map(declineFailure), tick);
                return;
            }

            Reject(context, command.Actor, command.Sequence, Map(failure), tick);
        }
    }

    /// <summary>Resolves a command handle into the durable identity of an eligible player.</summary>
    private static bool TryResolvePlayer(
        in SystemContext context,
        EntityHandle handle,
        out EntityKey key,
        out CommandRejectionReason reason)
    {
        key = EntityKey.Empty;
        reason = CommandRejectionReason.UnknownTarget;

        var world = context.World;
        if (!world.Entities.IsAlive(handle))
        {
            return false;
        }

        if (!world.Has<PlayerProfile>(handle) || !world.Has<Position>(handle) || !world.Has<VitalPools>(handle))
        {
            reason = CommandRejectionReason.InvalidState;
            return false;
        }

        if (world.Read<VitalPools>(handle).IsDead)
        {
            reason = CommandRejectionReason.InvalidState;
            return false;
        }

        if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
        {
            reason = CommandRejectionReason.InvalidState;
            return false;
        }

        key = world.Entities.Key(handle);
        reason = CommandRejectionReason.InvalidState;
        return !key.IsEmpty;
    }

    /// <summary>Maps a domain failure onto the stable rejection reason a client sees.</summary>
    private static CommandRejectionReason Map(PartyFailure failure) =>
        failure switch
        {
            PartyFailure.InvalidTarget => CommandRejectionReason.UnknownTarget,
            PartyFailure.NotInParty => CommandRejectionReason.InvalidState,
            PartyFailure.NotLeader => CommandRejectionReason.InvalidState,
            PartyFailure.TargetInParty => CommandRejectionReason.InvalidState,
            PartyFailure.PartyFull => CommandRejectionReason.InvalidState,
            PartyFailure.InvitePending => CommandRejectionReason.InvalidState,
            PartyFailure.InviteExpired => CommandRejectionReason.InvalidState,
            PartyFailure.NoInvite => CommandRejectionReason.InvalidState,
            PartyFailure.UnknownMember => CommandRejectionReason.UnknownTarget,
            PartyFailure.RegistryFull => CommandRejectionReason.InvalidState,
            _ => CommandRejectionReason.InvalidState,
        };

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason,
        Tick tick) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, tick));
}
