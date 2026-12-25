using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Chat;

/// <summary>
/// The authoritative chat validation and routing system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system consumes <see cref="ChatCommand"/> requests in buffer order and emits exactly one
/// <see cref="ChatMessageEvent"/> per accepted message. It writes no component, persists nothing, and
/// never touches the world; a line such as "/sit" that names an animation of the sender's own pictures is
/// left to the <see cref="EmoteSystem"/> and not said.
/// </para>
/// <para>
/// Validation is ordered and total: the actor must be a live player, the sender must not be muted or
/// banned by <see cref="IChatModerationQuery"/>, <see cref="ChatChannel.System"/> is server-only and is
/// rejected as <see cref="CommandRejectionReason.Unauthorized"/>, a sender may post at most
/// <see cref="MaxMessagesPerTick"/> messages per tick, and the sanitized text must be non-empty. The text
/// is decoded from <see cref="FixedString256"/>, stripped of every control character, has runs of
/// whitespace collapsed to one space, has leading and trailing whitespace removed, and is re-bounded to
/// 256 UTF-8 bytes. The event therefore carries the exact bytes every client must render, and never a
/// control character.
/// </para>
/// <para>
/// Private messages require a non-empty target name that resolves to a live player in the zone; the
/// emitted <see cref="ChatMessageEvent"/> carries that player's durable key, so delivery does not have to
/// re-resolve the client-supplied name. Party and trade messages are gated by
/// <see cref="IChatRoutingQuery"/> when one is injected; without it they are accepted and the event is the
/// seam W4-J consumes. Local and global messages need no audience lookup: delivery is the
/// session/replication layer's job and the event names the channel.
/// </para>
/// <para>
/// The per-tick rate limit keeps no state across ticks: it counts only the messages this system already
/// accepted for the same sender in the current tick, so a rejected attempt (a system-channel attempt, a
/// bad target, or unmanageable text) never consumes quota. This is a defensive simulation-side guard, not
/// the session rate limit: the hard per-session limit is enforced by W7-D ingress before a command reaches
/// this buffer. The accepted-sender scratch list is cleared at the start of every tick and is bounded by
/// the tick's chat commands; it is never authoritative state. The system draws no randomness and reads no
/// wall clock.
/// </para>
/// <para>
/// Chat reads <see cref="Position"/> and <see cref="Vitals"/> only for validation, and its ordering edges
/// name exactly the systems that write one of those two in this phase: movement writes
/// <see cref="Position"/>; combat, vitals regeneration, inventory, and equipment write
/// <see cref="Vitals"/>. Every edge removes a read-after-write hazard the graph would otherwise report, so
/// none is decorative: a player killed by combat, healed or drained through a container, or moved in this
/// tick is observed at its settled state before a queued chat is accepted. The system writes no component,
/// so chat never creates a write hazard of its own.
/// </para>
/// <para>
/// The sanitizer is the only allocating path in this system: the inline contract value is decoded once and
/// the filtered text is encoded once. The cost is bounded by 256 bytes per accepted command and is never
/// paid per entity, so a tick's chat work is proportional to the messages it carries, not to the zone
/// population. No LINQ, reflection, or unbounded collection is used.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [typeof(PlayerProfile), typeof(Position), typeof(VitalsComponent), typeof(Appearance)],
    After = [
        typeof(CryBits.Simulation.Systems.Movement.MovementSystem),
        typeof(CryBits.Simulation.Systems.Combat.CombatSystem),
        typeof(CryBits.Simulation.Systems.Vitals.VitalsRegenSystem),
        typeof(CryBits.Simulation.Systems.Inventory.InventorySystem),
        typeof(CryBits.Simulation.Systems.Equipment.EquipmentSystem),
    ],
    Cadence = 1)]
public sealed class ChatSystem : ISystem
{
    /// <summary>The maximum number of accepted messages one sender may post in one tick.</summary>
    public const int MaxMessagesPerTick = 3;

    private readonly IChatModerationQuery? _moderation;
    private readonly IChatRoutingQuery? _routing;
    private readonly List<EntityHandle> _acceptedSenders = [];

    /// <summary>Initializes the chat system.</summary>
    /// <param name="moderation">The mute and ban seam, or <see langword="null"/> when none is attached.</param>
    /// <param name="routing">The party and trade audience seam, or <see langword="null"/> until W4-J.</param>
    public ChatSystem(IChatModerationQuery? moderation = null, IChatRoutingQuery? routing = null)
    {
        _moderation = moderation;
        _routing = routing;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var pending = commands.Get<ChatCommand>();
        var world = context.World;
        _acceptedSenders.Clear();

        for (var index = 0; index < pending.Length; index++)
        {
            var command = pending[index];

            if (!TryValidateActor(world, command.Actor, out var reason))
            {
                Reject(context, command.Actor, command.Sequence, reason);
                continue;
            }

            // A command of the game is run by the event system, also for a player who may not speak. It
            // counts toward the sender's limit, which the event system applies to commands itself.
            if (command.Channel != ChatChannel.System && IsGameCommand(context, command.Message))
            {
                _acceptedSenders.Add(command.Actor);
                continue;
            }

            var sender = world.Entities.Key(command.Actor);
            if (_moderation is not null && _moderation.IsSilenced(sender))
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.Unauthorized);
                continue;
            }

            if (command.Channel == ChatChannel.System)
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.Unauthorized);
                continue;
            }

            if (CountAccepted(command.Actor) >= MaxMessagesPerTick)
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.RateLimited);
                continue;
            }

            if (!TrySanitize(command.Message, out var message))
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidMessage);
                continue;
            }

            if (!TryValidateAudience(world, sender, command, out var resolvedTarget, out reason))
            {
                Reject(context, command.Actor, command.Sequence, reason);
                continue;
            }

            // "/sit" starts the sender's own animation instead of saying it; the emote system plays it.
            if (Emotes.Named(context.Content, world, command.Actor, message.ToString()) is not null)
            {
                continue;
            }

            var target = command.Channel == ChatChannel.Private
                ? world.Entities.Key(resolvedTarget)
                : EntityKey.Empty;

            context.Events?.Emit(
                new ChatMessageEvent(command.Actor, command.Channel, message, context.Tick.Tick, target));
            _acceptedSenders.Add(command.Actor);
        }
    }

    private static bool IsGameCommand(in SystemContext context, in FixedString256 message) =>
        TrySanitize(message, out var line)
        && SlashLine.IsCommand(context.Content, line.ToString() ?? string.Empty);

    /// <summary>Counts the accepted messages of the same sender in this tick.</summary>
    private int CountAccepted(EntityHandle actor)
    {
        var count = 0;

        for (var index = 0; index < _acceptedSenders.Count; index++)
        {
            if (_acceptedSenders[index] == actor)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Validates that the sender is a live player with a position.</summary>
    private static bool TryValidateActor(World world, EntityHandle actor, out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (world.Has<VitalsComponent>(actor) && world.Read<VitalsComponent>(actor).IsDead)
        {
            return false;
        }

        if (!world.Has<PlayerProfile>(actor) || !world.Has<Position>(actor))
        {
            reason = CommandRejectionReason.Unauthorized;
            return false;
        }

        return true;
    }

    /// <summary>Validates the channel-specific audience rules and resolves a private recipient.</summary>
    /// <param name="world">The zone world.</param>
    /// <param name="sender">The durable identity of the sender.</param>
    /// <param name="command">The request being validated.</param>
    /// <param name="recipient">
    /// The zone-local handle of the private recipient, or <see cref="EntityHandle.None"/> for every other
    /// channel.
    /// </param>
    /// <param name="reason">The rejection reason when the audience is invalid.</param>
    /// <returns><see langword="true"/> when the channel-specific audience is acceptable.</returns>
    private bool TryValidateAudience(
        World world,
        EntityKey sender,
        in ChatCommand command,
        out EntityHandle recipient,
        out CommandRejectionReason reason)
    {
        recipient = EntityHandle.None;
        reason = CommandRejectionReason.InvalidState;

        switch (command.Channel)
        {
            case ChatChannel.Private:
                if (command.TargetName.IsEmpty
                    || !TryResolvePlayer(world, command.TargetName, out recipient))
                {
                    reason = CommandRejectionReason.UnknownTarget;
                    return false;
                }

                return true;

            case ChatChannel.Party:
            case ChatChannel.Trade:
                if (_routing is not null && !_routing.CanRoute(sender, command.Channel))
                {
                    reason = CommandRejectionReason.Unauthorized;
                    return false;
                }

                return true;

            default:
                return true;
        }
    }

    /// <summary>Finds the live player whose durable name matches the command target.</summary>
    private static bool TryResolvePlayer(World world, FixedString64 name, out EntityHandle handle)
    {
        foreach (var candidate in world.Query<PlayerProfile>())
        {
            if (world.Read<PlayerProfile>(candidate).Name.Equals(name))
            {
                handle = candidate;
                return true;
            }
        }

        handle = EntityHandle.None;
        return false;
    }

    /// <summary>
    /// Strips control characters and normalizes whitespace, re-bounding the result to 256 UTF-8 bytes.
    /// </summary>
    /// <param name="message">The accepted contract value.</param>
    /// <param name="sanitized">The filtered value, or <see langword="default"/> when nothing remains.</param>
    /// <returns><see langword="true"/> when at least one printable character remains.</returns>
    internal static bool TrySanitize(in FixedString256 message, out FixedString256 sanitized)
    {
        var text = message.ToString();
        Span<char> buffer = stackalloc char[FixedString256.Capacity];
        var length = 0;
        var pendingSpace = false;

        for (var index = 0; index < text.Length && length < buffer.Length; index++)
        {
            var character = text[index];

            if (char.IsControl(character))
            {
                pendingSpace = true;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && length > 0 && length < buffer.Length)
            {
                buffer[length++] = ' ';
            }

            pendingSpace = false;
            buffer[length++] = character;
        }

        if (length == 0)
        {
            sanitized = default;
            return false;
        }

        sanitized = FixedString256.From(new string(buffer[..length]));
        return !sanitized.IsEmpty;
    }

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
