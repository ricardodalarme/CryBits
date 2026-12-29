using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Chat;

/// <summary>
/// The authoritative chat validation and routing system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system consumes <see cref="SendChat"/> requests in buffer order and emits exactly one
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
    Name = "rpg.chat",
    Phase = SystemPhase.Simulation,
    Reads = [typeof(PlayerProfile), typeof(Position), typeof(VitalPools), typeof(Appearance), typeof(InventoryState)],
    RunsAfter = ["rpg.movement", "rpg.combat", "rpg.vitals_regen", "rpg.inventory", "rpg.equipment"],
    Cadence = 1
)]
public sealed partial class ChatSystem : ISystem
{
    /// <summary>The maximum number of accepted messages one sender may post in one tick.</summary>
    public const int MaxMessagesPerTick = 3;

    /// <summary>How often the same words can be written in a row.</summary>
    public const int MaxRepeats = 2;

    /// <summary>For how long the same words to the same readers count as a repeat.</summary>
    public const int RepeatSeconds = 10;

    /// <summary>The most item links one line holds.</summary>
    public const int MaxLinks = 3;

    private const string OfflineText = "ui.chat.refused.offline";
    private const string ReadOnlyText = "ui.chat.refused.read_only";
    private const string ConditionText = "ui.chat.refused.condition";
    private const string NoPartyText = "ui.chat.refused.no_party";
    private const string NoTradeText = "ui.chat.refused.no_trade";
    private const string WebAddressText = "ui.chat.refused.web_address";
    private const string RepeatText = "ui.chat.refused.repeat";
    private const string UnknownCommandText = "ui.chat.refused.unknown_command";
    private const string EmptyWhisperText = "ui.chat.refused.empty_whisper";
    private const string TooLongText = "ui.chat.refused.too_long";

    private readonly Dictionary<
        (EntityKey Sender, string Channel, EntityKey To),
        (string Line, int Times, long Tick)
    > _last = [];
    private readonly VariableStore? _variables;
    private readonly IPartyQuery? _parties;
    private readonly IGameDay? _day;
    private readonly IChatModerationQuery? _moderation;
    private readonly IChatRoutingQuery? _routing;
    private readonly ChatCooldownStore? _cooldowns;
    private readonly List<EntityHandle> _acceptedSenders = [];

    /// <summary>Initializes the chat system.</summary>
    /// <param name="moderation">The mute and ban seam, or <see langword="null"/> when none is attached.</param>
    /// <param name="routing">The party and trade audience seam, or <see langword="null"/> until W4-J.</param>
    /// <param name="variables">The variables for channel conditions.</param>
    /// <param name="parties">The parties, for channel conditions.</param>
    /// <param name="day">The calendar, for channel conditions.</param>
    /// <param name="cooldowns">Where waits between lines are kept.</param>
    public ChatSystem(
        IChatModerationQuery? moderation = null,
        IChatRoutingQuery? routing = null,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        IGameDay? day = null,
        ChatCooldownStore? cooldowns = null
    )
    {
        _variables = variables;
        _parties = parties;
        _day = day;
        _moderation = moderation;
        _routing = routing;
        _cooldowns = cooldowns;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var pending = commands.Get<PlayerCommand<SendChat>>();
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
            if (
                command.Command.Channel != ChatChannel.System
                && IsGameCommand(context, FixedString256.From(command.Command.Message))
            )
            {
                _acceptedSenders.Add(command.Actor);
                continue;
            }

            var sender = world.Entities.Key(command.Actor);
            if (_moderation is not null && _moderation.IsSilenced(sender))
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.Muted);
                continue;
            }

            if (command.Command.Channel == ChatChannel.System)
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.Unauthorized);
                continue;
            }

            if (CountAccepted(command.Actor) >= MaxMessagesPerTick)
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.RateLimited);
                continue;
            }

            if (!TrySanitize(FixedString256.From(command.Command.Message), out var typed))
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidMessage);
                continue;
            }

            var line = typed.ToString() ?? string.Empty;

            // "/sit" starts the sender's own animation instead of saying it; the emote system plays it.
            if (Emotes.Named(context.Content, world, command.Actor, line) is not null)
            {
                continue;
            }

            if (Say(context, command, sender, line))
            {
                _acceptedSenders.Add(command.Actor);
            }
        }
    }

    // Finds the channel, checks its rules and tells whoever hears it. Refusals are told to the writer.
    private bool Say(in SystemContext context, in PlayerCommand<SendChat> command, EntityKey sender, string line)
    {
        var world = context.World;
        var actor = command.Actor;
        ChatChannelDefinition? channel = null;
        var kind = command.Command.Channel;
        var recipient = EntityKey.Empty;
        var recipientName = default(FixedString64);

        // A mistyped command is told to its writer, so that no secret is said aloud.
        if (kind == ChatChannel.Local && line.StartsWith('/', StringComparison.Ordinal))
        {
            SlashLine.TryRead(line, out var word, out var rest);
            if (word is "w" or "whisper")
            {
                if (!TryTakeName(world, rest, out recipient, out recipientName, out line))
                {
                    var noWords = rest.Length == 0 || TryFind(world, rest, out _, out _);
                    return Refuse(context, command, noWords ? EmptyWhisperText : OfflineText);
                }

                kind = ChatChannel.Private;
            }
            else if (ChatChannelDefinition.Of(context.Content).FirstOrDefault(c => c.Command == word) is { } named)
            {
                channel = named;
                line = rest;
            }
            else
            {
                return Refuse(context, command, UnknownCommandText);
            }
        }
        else if (kind == ChatChannel.Private)
        {
            if (!TryFind(world, command.Command.TargetName ?? string.Empty, out recipient, out recipientName))
            {
                return Refuse(context, command, OfflineText);
            }
        }

        if (kind != ChatChannel.Private)
        {
            // A command names the channel; otherwise the audience asked for picks the first such channel.
            channel ??=
                kind == ChatChannel.Local
                    ? ChatChannelDefinition.Default(context.Content)
                    : ChatChannelDefinition.Of(context.Content).FirstOrDefault(c => KindOf(c.Range) == kind);
            if (channel is null || channel.ReadOnly)
            {
                return Refuse(context, command, ReadOnlyText);
            }

            kind = KindOf(channel.Range);
        }

        line = line.Trim();
        if (line.Length == 0)
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidMessage);
            return false;
        }

        if (channel is not null && !channel.Conditions.IsEmpty)
        {
            var conditions = new ConditionContext(
                world,
                context.Content,
                actor,
                variables: _variables,
                parties: _parties,
                tick: context.Tick,
                day: _day
            );
            if (!ConditionEvaluator.EvaluateAll(in conditions, channel.Conditions).Passed)
            {
                return Refuse(context, command, ConditionText);
            }
        }

        if (kind is ChatChannel.Party or ChatChannel.Trade && _routing is not null && !_routing.CanRoute(sender, kind))
        {
            return Refuse(context, command, kind == ChatChannel.Party ? NoPartyText : NoTradeText);
        }

        if (channel?.AllowWebAddresses != true && HasWebAddress(line))
        {
            return Refuse(context, command, WebAddressText);
        }

        var now = context.Tick.Tick.Value;
        var waitKey = channel is { WaitSeconds: > 0 } ? channel.Command : null;
        var wait = (long)(channel?.WaitSeconds ?? 0) * context.Tick.Rate.Hertz;
        if (waitKey is not null && _cooldowns is not null)
        {
            // Ticks start again with the server, so a time further off than the wait is from before.
            var ready = _cooldowns.GetNumber(sender.Value, waitKey);
            if (ready > now && ready - now <= wait)
            {
                Reject(context, actor, command.Sequence, CommandRejectionReason.OnCooldown);
                return false;
            }
        }

        var linked = WithLinks(world, actor, Calmed(line));
        if (Encoding.UTF8.GetByteCount(linked) > FixedString256.Capacity)
        {
            // Cutting it would leave half a link on every screen.
            return Refuse(context, command, TooLongText);
        }

        if (IsRepeat((sender, channel?.Command ?? string.Empty, recipient), line, now, context.Tick.Rate.Hertz))
        {
            return Refuse(context, command, RepeatText);
        }

        line = linked;
        var message = FixedString256.From(line);
        if (waitKey is not null)
        {
            _cooldowns?.SetNumber(sender.Value, waitKey, now + wait);
        }

        var profile = world.Read<PlayerProfile>(actor);
        var name = profile.Mark.IsEmpty ? profile.Name : FixedString64.Join(profile.Mark, profile.Name);
        var fact = new ChatMessageEvent(
            actor,
            kind,
            message,
            context.Tick.Tick,
            recipient,
            FixedString64.From(channel?.Command ?? string.Empty),
            sender,
            name,
            recipientName
        );

        if (kind is ChatChannel.Party or ChatChannel.Trade && _routing is not null)
        {
            Span<EntityKey> members = stackalloc EntityKey[PartyRegistry.MaxMembers];
            var count = _routing.Audience(sender, kind, members);
            if (count > 0)
            {
                for (var index = 0; index < count; index++)
                {
                    context.Events?.Emit(fact with { Target = members[index] });
                }

                return true;
            }
        }

        context.Events?.Emit(fact);
        return true;
    }

    private static ChatChannel KindOf(ChatRange range) =>
        range switch
        {
            ChatRange.Map => ChatChannel.Map,
            ChatRange.Server => ChatChannel.Global,
            ChatRange.Party => ChatChannel.Party,
            ChatRange.Trade => ChatChannel.Trade,
            _ => ChatChannel.Local,
        };

    // A name can have spaces, so the longest start of the line that names a player wins.
    private bool TryTakeName(World world, string rest, out EntityKey player, out FixedString64 name, out string message)
    {
        for (
            var end = rest.LastIndexOf(' ', StringComparison.Ordinal);
            end > 0;
            end = rest.LastIndexOf(' ', end - 1, StringComparison.Ordinal)
        )
        {
            if (TryFind(world, rest[..end], out player, out name))
            {
                message = rest[(end + 1)..];
                return true;
            }
        }

        player = EntityKey.Empty;
        name = default;
        message = string.Empty;
        return false;
    }

    private bool TryFind(World world, string typed, out EntityKey player, out FixedString64 name)
    {
        if (typed.Length > 0)
        {
            foreach (var candidate in world.Query<PlayerProfile>())
            {
                var profile = world.Read<PlayerProfile>(candidate);
                if (string.Equals(profile.Name.ToString(), typed, StringComparison.OrdinalIgnoreCase))
                {
                    player = world.Entities.Key(candidate);
                    name = profile.Name;
                    return true;
                }
            }

            if (_routing is not null && _routing.TryFindPlayer(typed, out player, out name))
            {
                return true;
            }
        }

        player = EntityKey.Empty;
        name = default;
        return false;
    }

    // Turns "{bag:3}" into a link to what the writer really holds there; a link cannot be typed by hand.
    private static string WithLinks(World world, EntityHandle actor, string line)
    {
        line = line.Replace(ChatText.ItemPrefix, "{item ", StringComparison.Ordinal);
        var links = 0;
        for (
            var at = line.IndexOf(ChatText.BagPrefix, StringComparison.Ordinal);
            at >= 0 && links < MaxLinks;
            at = line.IndexOf(ChatText.BagPrefix, at + 1, StringComparison.Ordinal)
        )
        {
            var start = at + ChatText.BagPrefix.Length;
            var end = line.IndexOf('}', start, StringComparison.Ordinal);
            if (
                end < 0
                || !int.TryParse(
                    line.AsSpan(start, end - start),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var slot
                )
                || slot >= InventoryState.Capacity
                || !world.Has<InventoryState>(actor)
            )
            {
                continue;
            }

            var stack = world.Read<InventoryState>(actor).GetSlot(slot);
            if (!stack.IsEmpty)
            {
                line = string.Concat(line.AsSpan(0, at), ChatText.ItemLink(stack.Item.Value), line.AsSpan(end + 1));
                links++;
            }
        }

        return line;
    }

    private static bool HasWebAddress(string line) =>
        line.Contains("://", StringComparison.Ordinal) || WebAddress().IsMatch(line);

    // "www." or a name with a common ending, such as "spam.example/buy".
    [GeneratedRegex(
        @"www\.|[a-z0-9-]\.(com|net|org|io|gg|br|co|tv|xyz|info|biz|ru|cn|uk|app|dev|site|online|shop|top|link|ly|club|store|example|invalid|test)(?![a-z0-9-])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex WebAddress();

    // A shout in capital letters is said in small ones.
    private static string Calmed(string line)
    {
        var upper = line.Count(char.IsUpper);
        var lower = line.Count(char.IsLower);
        return upper >= 8 && upper > 3 * lower ? line.ToLowerInvariant() : line;
    }

    // The same words to the same readers more than twice in a row, shortly after each other, are refused.
    // Kept by the zone only, so it is never saved.
    private bool IsRepeat((EntityKey, string, EntityKey) to, string line, long now, int hertz)
    {
        var times =
            _last.TryGetValue(to, out var last)
            && now - last.Tick < (long)RepeatSeconds * hertz
            && string.Equals(last.Line, line, StringComparison.OrdinalIgnoreCase)
                ? last.Times + 1
                : 1;
        if (times > MaxRepeats)
        {
            return true;
        }

        _last[to] = (line, times, now);
        return false;
    }

    private static bool Refuse(in SystemContext context, in PlayerCommand<SendChat> command, string textKey)
    {
        context.Events?.Emit(
            new CommandRejectedEvent(
                command.Actor,
                command.Sequence,
                CommandRejectionReason.Custom,
                context.Tick.Tick,
                RefusalText.From(textKey)
            )
        );
        return false;
    }

    private static bool IsGameCommand(in SystemContext context, in FixedString256 message) =>
        TrySanitize(message, out var line) && SlashLine.IsCommand(context.Content, line.ToString() ?? string.Empty);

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

        if (world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead)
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
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
