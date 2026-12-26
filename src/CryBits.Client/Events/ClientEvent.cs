using CryBits.Gameplay.Shared.Chat;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Content.Catalogs;
using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Core.Math;

namespace CryBits.Client.Events;

/// <summary>
/// What happened, from the point of view of the user interface and the audio layer.
/// </summary>
/// <remarks>
/// The values are stable: a consumer switches on them and a new kind is appended, never renumbered.
/// </remarks>
public enum ClientEventKind : byte
{
    /// <summary>One entity damaged another.</summary>
    Damage = 0,

    /// <summary>A chat message arrived.</summary>
    Chat = 1,

    /// <summary>A shop transaction completed.</summary>
    Shop = 2,

    /// <summary>A party membership changed.</summary>
    Party = 3,

    /// <summary>A trade completed.</summary>
    Trade = 4,

    /// <summary>An entity gained a level.</summary>
    LevelUp = 5,

    /// <summary>The server rejected a command this client sent.</summary>
    CommandRejected = 6,

    /// <summary>An entity changed tile.</summary>
    EntityMoved = 7,

    /// <summary>An entity died.</summary>
    EntityDied = 8,

    /// <summary>An entity appeared in the replica.</summary>
    EntitySpawned = 9,

    /// <summary>An entity left the replica.</summary>
    EntityDespawned = 10,

    /// <summary>A keyframe replaced the replica's live set; rebuild per-entity UI state.</summary>
    ReplicaReset = 11,

    /// <summary>An entity was awarded experience.</summary>
    Experience = 12,

    /// <summary>A shop opened for the local player.</summary>
    ShopOpened = 13,

    /// <summary>The server closed the local player's shop.</summary>
    ShopClosed = 14,

    /// <summary>A dialogue node is shown to the local player.</summary>
    DialogueShown = 15,

    /// <summary>The local player's dialogue closed.</summary>
    DialogueClosed = 16,

    /// <summary>The party roster, with member names and vitals, was pushed.</summary>
    PartyRoster = 17,

    /// <summary>The visible state of an open trade changed.</summary>
    TradeUpdated = 18,

    /// <summary>A spell was started, cast, interrupted or learned.</summary>
    Spell = 19,

    /// <summary>A map event showed or played something.</summary>
    EventCue = 20,

    /// <summary>A visual effect to show.</summary>
    VisualCue = 21,

    /// <summary>A character picked something up.</summary>
    PickUp = 22,

    /// <summary>The marks of the player's map arrived.</summary>
    MapMarks = 23,

    /// <summary>The server told what the character has explored of a map.</summary>
    MapExplored = 24,
}

/// <summary>
/// One immutable fact for the user interface and the audio layer.
/// </summary>
/// <remarks>
/// <para>
/// The event is a flat, allocation-free value keyed by durable <see cref="EntityKey"/> identities, never
/// by zone-local handles: the UI outlives one zone, one alias table, and one session. A field that does
/// not apply to <see cref="Kind"/> keeps its default, which keeps the type copyable inside a ring buffer
/// without boxing or inheritance.
/// </para>
/// <para>
/// <see cref="Detail"/> is a kind-specific number: for <see cref="ClientEventKind.Damage"/> it is the
/// <c>HitOutcome</c> value (and <see cref="Price"/> is what a shield absorbed), for <see cref="ClientEventKind.Party"/> it is the
/// <see cref="PartyChangeKind"/> value, for <see cref="ClientEventKind.CommandRejected"/> it is the
/// <see cref="CommandRejectionReason"/> value, and for <see cref="ClientEventKind.DialogueShown"/> it is
/// the offered-choices bitmask while <see cref="Amount"/> is the node index.
/// </para>
/// <para>
/// <see cref="ClientEventKind.ReplicaReset"/> is published before the keyframe's spawn events. It means
/// the entire live set was replaced: the UI must drop every per-entity cache it built from the previous
/// set and rebuild from <c>ReplicaWorld</c> rather than carrying the cache across the keyframe. The new
/// spawns are published in the same pass, so the replica holds the new set by the time the consumer
/// drains the stream. It is not a despawn for each old entity, because a keyframe is a replacement, not
/// an ordered sequence of removals.
/// </para>
/// <para>
/// <see cref="Channel"/>, <see cref="PartyChangeKind"/>, and <see cref="CommandRejectionReason"/> are the
/// shared contract enums, declared once in <c>CryBits.Contracts</c>. The client references the contracts
/// directly, so an event carries the same value the wire and simulation use.
/// </para>
/// <para>
/// <see cref="Message"/> is the only reference field and is only set for chat. Strings are immutable, so
/// publishing one never hands out mutable state.
/// </para>
/// </remarks>
/// <param name="Kind">What happened.</param>
/// <param name="ServerTick">The authoritative tick the fact belongs to.</param>
/// <param name="Subject">The entity the fact is about.</param>
/// <param name="Target">The second entity involved, or <see cref="EntityKey.Empty"/>.</param>
/// <param name="Amount">A kind-specific count: damage, item amount, or level.</param>
/// <param name="Price">The total price of a shop transaction, or zero.</param>
/// <param name="Detail">A kind-specific flag or enum value.</param>
/// <param name="Channel">The chat channel, for chat events.</param>
/// <param name="Item">The item involved, for shop events.</param>
/// <param name="Message">The chat text, or <see langword="null"/>.</param>
public readonly record struct ClientEvent(
    ClientEventKind Kind,
    ulong ServerTick,
    EntityKey Subject,
    EntityKey Target,
    int Amount,
    int Price,
    int Detail,
    ChatChannel Channel,
    ContentId<ItemDefinition> Item,
    string? Message)
{
    /// <summary>Gets what did the damage, for <see cref="ClientEventKind.Damage"/>.</summary>
    public DamageSource Source { get; init; }

    /// <summary>Gets the shop, for <see cref="ClientEventKind.ShopOpened"/>.</summary>
    public ContentId<ShopDefinition> ShopId { get; init; }

    /// <summary>Gets the speaker NPC, for <see cref="ClientEventKind.DialogueShown"/>.</summary>
    public ContentId<NpcDefinition> SpeakerId { get; init; }

    /// <summary>
    /// Gets the conversation, for <see cref="ClientEventKind.DialogueShown"/>, or empty for a single line.
    /// </summary>
    public ContentId<DialogueDefinition> DialogueId { get; init; }

    /// <summary>Gets the members of the party pushed by a <see cref="ClientEventKind.PartyRoster"/> event.</summary>
    public ImmutableArray<ClientPartyMember> PartyMembers { get; init; }

    /// <summary>Gets the marks of a <see cref="ClientEventKind.MapMarks"/> event.</summary>
    public ImmutableArray<MapMark> Marks { get; init; }

    /// <summary>Gets the map of a <see cref="ClientEventKind.MapMarks"/> event.</summary>
    public MapId Map { get; init; }

    /// <summary>Gets the chunks of a <see cref="ClientEventKind.MapExplored"/> event.</summary>
    public ImmutableArray<ExploredChunk> Chunks { get; init; }

    /// <summary>Gets the local player's offers in a <see cref="ClientEventKind.TradeUpdated"/> event.</summary>
    public ImmutableArray<ClientTradeOffer> OwnOffers { get; init; }

    /// <summary>Gets the partner's offers in a <see cref="ClientEventKind.TradeUpdated"/> event.</summary>
    public ImmutableArray<ClientTradeOffer> PartnerOffers { get; init; }

    /// <summary>Gets whether the local player confirmed the trade version in a trade event.</summary>
    public bool OwnConfirmed { get; init; }

    /// <summary>Gets whether the partner confirmed the trade version in a trade event.</summary>
    public bool PartnerConfirmed { get; init; }

    /// <summary>Creates a report of explored ground.</summary>
    public static ClientEvent Explored(MapId map, ImmutableArray<ExploredChunk> chunks) =>
        new(ClientEventKind.MapExplored, 0, EntityKey.Empty, EntityKey.Empty, 0, 0, 0, default, default, null)
        {
            Map = map,
            Chunks = chunks,
        };

    /// <summary>Creates an event with every mark of one map.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="map">The map.</param>
    /// <param name="marks">The marks, which replace the earlier ones.</param>
    /// <returns>The event.</returns>
    public static ClientEvent MapMarked(ulong serverTick, MapId map, ImmutableArray<MapMark> marks) =>
        new(ClientEventKind.MapMarks, serverTick, EntityKey.Empty, EntityKey.Empty, 0, 0, 0, default, default, null)
        {
            Map = map,
            Marks = marks,
        };

    /// <summary>Creates a shop-opened event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player the shop opened for.</param>
    /// <param name="shop">The shop.</param>
    /// <returns>The event.</returns>
    public static ClientEvent ShopOpened(ulong serverTick, EntityKey entity, ContentId<ShopDefinition> shop) =>
        new(ClientEventKind.ShopOpened, serverTick, entity, EntityKey.Empty, 0, 0, 0, default, default, null) { ShopId = shop };

    /// <summary>Creates a shop-closed event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player whose shop closed.</param>
    /// <returns>The event.</returns>
    public static ClientEvent ShopClosed(ulong serverTick, EntityKey entity) =>
        new(ClientEventKind.ShopClosed, serverTick, entity, EntityKey.Empty, 0, 0, 0, default, default, null);

    /// <summary>Creates a dialogue-shown event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player the dialogue is shown to.</param>
    /// <param name="speaker">The NPC that speaks.</param>
    /// <param name="dialogue">The conversation, or empty for a single line.</param>
    /// <param name="node">The node index.</param>
    /// <param name="choices">The offered-choices bitmask.</param>
    /// <returns>The event.</returns>
    public static ClientEvent DialogueShown(
        ulong serverTick,
        EntityKey entity,
        ContentId<NpcDefinition> speaker,
        ContentId<DialogueDefinition> dialogue,
        int node,
        int choices) =>
        new(ClientEventKind.DialogueShown, serverTick, entity, EntityKey.Empty, node, 0, choices, default, default, null)
        {
            SpeakerId = speaker,
            DialogueId = dialogue,
        };

    /// <summary>Creates a dialogue-closed event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player whose dialogue closed.</param>
    /// <returns>The event.</returns>
    public static ClientEvent DialogueClosed(ulong serverTick, EntityKey entity) =>
        new(ClientEventKind.DialogueClosed, serverTick, entity, EntityKey.Empty, 0, 0, 0, default, default, null);

    /// <summary>Creates a damage event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="attacker">The entity that dealt the damage.</param>
    /// <param name="victim">The entity that took it.</param>
    /// <param name="amount">The damage amount (or heal amount when outcome is Heal).</param>
    /// <param name="critical">Whether the hit was critical.</param>
    /// <param name="outcome">The hit outcome (normal, crit, miss, dodge, block, immune, absorbed, heal).</param>
    /// <param name="shieldAbsorbed">Amount of damage absorbed by shields.</param>
    /// <param name="source">What did it.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Damage(
        ulong serverTick,
        EntityKey attacker,
        EntityKey victim,
        int amount,
        bool critical,
        HitOutcome outcome = HitOutcome.Normal,
        int shieldAbsorbed = 0,
        DamageSource source = DamageSource.Swing)
    {
        var resolved = outcome == HitOutcome.Normal && critical ? HitOutcome.Critical : outcome;
        return new(ClientEventKind.Damage, serverTick, attacker, victim, amount, shieldAbsorbed, (int)resolved, default, default, null)
        {
            Source = source,
        };
    }

    /// <summary>Creates an event cue. <c>Message</c> is the event, <c>Amount</c> the page and <c>Detail</c> the step.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="player">The player it is for.</param>
    /// <param name="eventId">The event identity.</param>
    /// <param name="page">The page that runs.</param>
    /// <param name="step">The step of the compiled page.</param>
    /// <param name="values">The values of the text codes in the words of the command.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EventCue(
        ulong serverTick, EntityKey player, Guid eventId, int page, int step, ImmutableArray<string> values) =>
        new(ClientEventKind.EventCue, serverTick, player, EntityKey.Empty, page, 0, step, default, default, eventId.ToString("D"))
        {
            TextValues = values,
        };

    /// <summary>The values of the text codes, for <see cref="ClientEventKind.EventCue"/>.</summary>
    public ImmutableArray<string> TextValues { get; init; }

    /// <summary>The command a cue names, or <see langword="null"/> when the content does not have it.</summary>
    /// <param name="content">The loaded content.</param>
    /// <returns>The command.</returns>
    public EventCommand? CueCommand(ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (Kind != ClientEventKind.EventCue
            || !Guid.TryParse(Message, out var id)
            || !content.Definitions.Events.TryGet(new ContentId<EventDefinition>(id), out var definition)
            || (uint)Amount >= (uint)definition.Pages.Length)
        {
            return null;
        }

        var program = EventProgram.Compile(definition.Pages[Amount].Commands, content.Definitions.Events);
        return (uint)Detail < (uint)program.Length ? program[Detail].Command : null;
    }

    /// <summary>The visual effect, for <see cref="ClientEventKind.VisualCue"/>.</summary>
    public ContentId<VisualEffectDefinition> Visual { get; init; }

    /// <summary>Where the effect happens, for <see cref="ClientEventKind.VisualCue"/>.</summary>
    public WorldPosition At { get; init; }

    /// <summary>Whether a visual cue waits for the swing of its source to land.</summary>
    public bool OnBlow { get; init; }

    /// <summary>Whether a visual cue is the swing of a weapon.</summary>
    public bool Swing { get; init; }

    /// <summary>Creates a pickup event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">Who picked something up.</param>
    /// <returns>The event.</returns>
    public static ClientEvent PickUp(ulong serverTick, EntityKey entity) =>
        new(ClientEventKind.PickUp, serverTick, entity, EntityKey.Empty, 0, 0, 0, default, default, null);

    /// <summary>Creates a visual cue.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The character it is on, or empty for a place.</param>
    /// <param name="visual">The effect.</param>
    /// <param name="at">Where it happens.</param>
    /// <param name="source">The character who caused it, where a beam starts.</param>
    /// <param name="onBlow">Whether it waits for the swing of <paramref name="source"/> to land.</param>
    /// <param name="swing">Whether it is the swing of a weapon.</param>
    /// <returns>The event.</returns>
    public static ClientEvent VisualCue(
        ulong serverTick, EntityKey entity, ContentId<VisualEffectDefinition> visual, WorldPosition at,
        EntityKey source = default, bool onBlow = false, bool swing = false) =>
        new(ClientEventKind.VisualCue, serverTick, entity, source, 0, 0, 0, default, default, null)
        {
            Visual = visual,
            At = at,
            OnBlow = onBlow,
            Swing = swing,
        };

    /// <summary>Creates a spell event. <c>Detail</c> is the kind and <c>Message</c> the spell identity.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="caster">The caster or learner.</param>
    /// <param name="target">The chosen character, or empty.</param>
    /// <param name="spell">The spell identity.</param>
    /// <param name="kind">What happened.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Spell(ulong serverTick, EntityKey caster, EntityKey target, Guid spell, SpellEventKind kind) =>
        new(ClientEventKind.Spell, serverTick, caster, target, 0, 0, (int)kind, default, default, spell.ToString("D"));

    /// <summary>Creates a chat event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="sender">The entity that sent the message.</param>
    /// <param name="channel">The chat channel.</param>
    /// <param name="message">The message text.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Chat(ulong serverTick, EntityKey sender, ChatChannel channel, string message) =>
        new(ClientEventKind.Chat, serverTick, sender, EntityKey.Empty, 0, 0, 0, channel, default, message);

    /// <summary>Creates a shop event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that traded with the shop.</param>
    /// <param name="item">The item that changed hands.</param>
    /// <param name="amount">The number of items.</param>
    /// <param name="totalPrice">The total price paid or received.</param>
    /// <param name="bought">Whether the local entity bought (true) or sold (false); carried in Detail.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Shop(
        ulong serverTick,
        EntityKey entity,
        ContentId<ItemDefinition> item,
        int amount,
        int totalPrice,
        bool bought = true) =>
        new(ClientEventKind.Shop, serverTick, entity, EntityKey.Empty, amount, totalPrice, bought ? 1 : 0, default, item, null);

    /// <summary>Creates a party event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity whose party membership changed.</param>
    /// <param name="change">The kind of change.</param>
    /// <param name="leader">The leader's durable identity, or the inviter for an invitation.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Party(
        ulong serverTick,
        EntityKey entity,
        PartyChangeKind change,
        EntityKey leader = default) =>
        new(ClientEventKind.Party, serverTick, entity, leader, 0, 0, (int)change, default, default, null);

    /// <summary>Creates a party-roster event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="leader">The leader's durable identity, or empty when the party dissolved.</param>
    /// <param name="members">The members in join order.</param>
    /// <returns>The event.</returns>
    public static ClientEvent PartyRoster(
        ulong serverTick,
        EntityKey leader,
        ImmutableArray<ClientPartyMember> members) =>
        new(ClientEventKind.PartyRoster, serverTick, leader, EntityKey.Empty, 0, 0, 0, default, default, null)
        {
            PartyMembers = members,
        };

    /// <summary>Creates a visible trade-state update event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="self">The local player's durable identity.</param>
    /// <param name="partner">The other participant's durable identity.</param>
    /// <param name="change">The kind of visible change.</param>
    /// <param name="version">The offer version.</param>
    /// <param name="ownConfirmed">Whether the local player confirmed the version.</param>
    /// <param name="partnerConfirmed">Whether the partner confirmed the version.</param>
    /// <param name="ownOffers">The local player's offers.</param>
    /// <param name="partnerOffers">The partner's offers.</param>
    /// <returns>The event.</returns>
    public static ClientEvent TradeUpdated(
        ulong serverTick,
        EntityKey self,
        EntityKey partner,
        TradeChangeKind change,
        int version,
        bool ownConfirmed,
        bool partnerConfirmed,
        ImmutableArray<ClientTradeOffer> ownOffers,
        ImmutableArray<ClientTradeOffer> partnerOffers) =>
        new(ClientEventKind.TradeUpdated, serverTick, self, partner, version, 0, (int)change, default, default, null)
        {
            OwnConfirmed = ownConfirmed,
            PartnerConfirmed = partnerConfirmed,
            OwnOffers = ownOffers,
            PartnerOffers = partnerOffers,
        };

    /// <summary>Creates a trade event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="first">The first trader.</param>
    /// <param name="second">The second trader.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Trade(ulong serverTick, EntityKey first, EntityKey second) =>
        new(ClientEventKind.Trade, serverTick, first, second, 0, 0, 0, default, default, null);

    /// <summary>Creates an experience award event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that was awarded.</param>
    /// <param name="amount">The experience, negative for a correction.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Experience(ulong serverTick, EntityKey entity, int amount) =>
        new(ClientEventKind.Experience, serverTick, entity, EntityKey.Empty, amount, 0, 0, default, default, null);

    /// <summary>Creates a level-up event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that gained the level.</param>
    /// <param name="level">The new level.</param>
    /// <returns>The event.</returns>
    public static ClientEvent LevelUp(ulong serverTick, EntityKey entity, int level) =>
        new(ClientEventKind.LevelUp, serverTick, entity, EntityKey.Empty, level, 0, 0, default, default, null);

    /// <summary>Creates a command-rejected event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity whose command was rejected.</param>
    /// <param name="reason">The structured rejection reason.</param>
    /// <returns>The event.</returns>
    public static ClientEvent CommandRejected(
        ulong serverTick,
        EntityKey entity,
        CommandRejectionReason reason) =>
        new(ClientEventKind.CommandRejected, serverTick, entity, EntityKey.Empty, 0, 0, (int)reason, default, default, null);

    /// <summary>Creates an entity-moved event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that moved.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EntityMoved(ulong serverTick, EntityKey entity) =>
        new(ClientEventKind.EntityMoved, serverTick, entity, EntityKey.Empty, 0, 0, 0, default, default, null);

    /// <summary>Creates an entity-died event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that died.</param>
    /// <param name="killer">The entity that killed it, or <see cref="EntityKey.Empty"/>.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EntityDied(ulong serverTick, EntityKey entity, EntityKey killer) =>
        new(ClientEventKind.EntityDied, serverTick, entity, killer, 0, 0, 0, default, default, null);

    /// <summary>Creates an entity-spawned event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that appeared.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EntitySpawned(ulong serverTick, EntityKey entity) =>
        new(ClientEventKind.EntitySpawned, serverTick, entity, EntityKey.Empty, 0, 0, 0, default, default, null);

    /// <summary>Creates an entity-despawned event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that left.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EntityDespawned(ulong serverTick, EntityKey entity) =>
        new(ClientEventKind.EntityDespawned, serverTick, entity, EntityKey.Empty, 0, 0, 0, default, default, null);

    /// <summary>Creates a replica-reset event.</summary>
    /// <param name="serverTick">The authoritative tick of the keyframe.</param>
    /// <returns>The event.</returns>
    /// <remarks>
    /// Published once per keyframe that replaces a non-empty live set, before the spawns of the new set.
    /// The subject is empty: the reset is about the whole replica, not one entity.
    /// </remarks>
    public static ClientEvent ReplicaReset(ulong serverTick) =>
        new(ClientEventKind.ReplicaReset, serverTick, EntityKey.Empty, EntityKey.Empty, 0, 0, 0, default, default, null);
}
