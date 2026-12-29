using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Social;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Client.Events;

/// <summary>
/// One immutable fact for the user interface and the audio layer. A consumer matches on the type; a game adds
/// its own by deriving a record, and publishes it from an event handler of its client module.
/// </summary>
/// <remarks>
/// Entities are named by durable <see cref="EntityKey"/>, never by zone-local handles: the UI outlives one zone,
/// one alias table, and one session.
/// </remarks>
public abstract record ClientEvent
{
    /// <summary>The authoritative tick the fact belongs to.</summary>
    public ulong ServerTick { get; init; }

    /// <summary>The entity the fact is about.</summary>
    public EntityKey Subject { get; init; }

    /// <summary>The second entity involved, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey Target { get; init; }

    /// <summary>Creates a crafting-opened event.</summary>
    public static ClientEvent CraftingOpened(
        ulong serverTick,
        EntityKey entity,
        ContentId<CraftingStationDefinition> station
    ) =>
        new CraftingOpenedRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            StationId = station,
        };

    /// <summary>Creates a crafting-closed event.</summary>
    public static ClientEvent CraftingClosed(ulong serverTick, EntityKey entity) =>
        new CraftingClosedRaised { ServerTick = serverTick, Subject = entity };

    /// <summary>Creates a recipe-made event.</summary>
    public static ClientEvent Crafted(ulong serverTick, EntityKey entity, ContentId<RecipeDefinition> recipe) =>
        new CraftedRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            RecipeId = recipe,
        };

    /// <summary>Creates a recipe-learned event.</summary>
    public static ClientEvent RecipeLearned(ulong serverTick, EntityKey entity, ContentId<RecipeDefinition> recipe) =>
        new RecipeLearnedRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            RecipeId = recipe,
        };

    /// <summary>Creates a recipe-checked event.</summary>
    public static ClientEvent RecipeChecked(
        ulong serverTick,
        EntityKey entity,
        ContentId<RecipeDefinition> recipe,
        bool allowed
    ) =>
        new RecipeCheckedRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            RecipeId = recipe,
            Allowed = allowed,
        };

    /// <summary>Creates a recipe-failed event.</summary>
    public static ClientEvent CraftFailed(ulong serverTick, EntityKey entity, ContentId<RecipeDefinition> recipe) =>
        new CraftFailedRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            RecipeId = recipe,
        };

    /// <summary>Creates a profession-level event.</summary>
    public static ClientEvent ProfessionLevel(
        ulong serverTick,
        EntityKey entity,
        ContentId<ProfessionDefinition> profession,
        int level
    ) =>
        new ProfessionLevelRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            ProfessionId = profession,
            Level = level,
        };

    /// <summary>Creates a gathered event.</summary>
    public static ClientEvent Gathered(
        ulong serverTick,
        EntityKey entity,
        ContentId<ItemDefinition> item,
        int amount
    ) =>
        new GatheredRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            ItemId = item,
            Amount = amount,
        };

    /// <summary>Creates an event for what another player leaves open.</summary>
    public static ClientEvent PlayerInspected(EntityKey viewer, InspectionNotice seen) =>
        new PlayerInspectedRaised
        {
            ServerTick = (ulong)seen.Tick.Value,
            Subject = viewer,
            Seen = seen,
        };

    /// <summary>Creates a bank-shown event.</summary>
    public static ClientEvent BankShown(EntityKey entity, BankShownEvent bank) =>
        new BankShownRaised
        {
            ServerTick = (ulong)bank.Tick.Value,
            Subject = entity,
            Bank = bank,
        };

    /// <summary>Creates a bank-closed event.</summary>
    public static ClientEvent BankClosed(ulong serverTick, EntityKey entity) =>
        new BankClosedRaised { ServerTick = serverTick, Subject = entity };

    /// <summary>Creates a report of explored ground.</summary>
    public static ClientEvent Explored(MapId map, ImmutableArray<ExploredChunk> chunks) =>
        new MapExploredRaised { Map = map, Chunks = chunks };

    /// <summary>Creates an event with every mark of one map.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="map">The map.</param>
    /// <param name="marks">The marks, which replace the earlier ones.</param>
    /// <returns>The event.</returns>
    public static ClientEvent MapMarked(ulong serverTick, MapId map, ImmutableArray<MapMark> marks) =>
        new MapMarksRaised
        {
            ServerTick = serverTick,
            Map = map,
            Marks = marks,
        };

    /// <summary>Creates a shop-opened event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player the shop opened for.</param>
    /// <param name="shop">The shop.</param>
    /// <returns>The event.</returns>
    public static ClientEvent ShopOpened(ulong serverTick, EntityKey entity, ContentId<ShopDefinition> shop) =>
        new ShopOpenedRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            ShopId = shop,
        };

    /// <summary>Creates a shop-closed event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player whose shop closed.</param>
    /// <returns>The event.</returns>
    public static ClientEvent ShopClosed(ulong serverTick, EntityKey entity) =>
        new ShopClosedRaised { ServerTick = serverTick, Subject = entity };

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
        int choices
    ) =>
        new DialogueShownRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            Node = node,
            Choices = choices,
            SpeakerId = speaker,
            DialogueId = dialogue,
        };

    /// <summary>Creates a dialogue-closed event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player whose dialogue closed.</param>
    /// <returns>The event.</returns>
    public static ClientEvent DialogueClosed(ulong serverTick, EntityKey entity) =>
        new DialogueClosedRaised { ServerTick = serverTick, Subject = entity };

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
        DamageSource source = DamageSource.Swing
    )
    {
        var resolved = outcome == HitOutcome.Normal && critical ? HitOutcome.Critical : outcome;
        return new DamageRaised
        {
            ServerTick = serverTick,
            Subject = attacker,
            Target = victim,
            DamageAmount = amount,
            ShieldAbsorbed = shieldAbsorbed,
            Outcome = resolved,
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
        ulong serverTick,
        EntityKey player,
        Guid eventId,
        int page,
        int step,
        ImmutableArray<string> values
    ) =>
        new EventCueRaised
        {
            ServerTick = serverTick,
            Subject = player,
            EventId = eventId,
            Page = page,
            Step = step,
            TextValues = values,
        };

    /// <summary>Creates a pickup event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">Who picked something up.</param>
    /// <returns>The event.</returns>
    public static ClientEvent PickUp(ulong serverTick, EntityKey entity) =>
        new PickUpRaised { ServerTick = serverTick, Subject = entity };

    /// <summary>Creates an attack that hit nobody.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="attacker">Who swung.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Swung(ulong serverTick, EntityKey attacker) =>
        new SwungRaised { ServerTick = serverTick, Subject = attacker };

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
        ulong serverTick,
        EntityKey entity,
        ContentId<VisualEffectDefinition> visual,
        WorldPosition at,
        EntityKey source = default,
        bool onBlow = false,
        bool swing = false
    ) =>
        new VisualCueRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            Target = source,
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
    public static ClientEvent Spell(
        ulong serverTick,
        EntityKey caster,
        EntityKey target,
        Guid spell,
        SpellEventKind kind
    ) =>
        new SpellRaised
        {
            ServerTick = serverTick,
            Subject = caster,
            Target = target,
            Kind = kind,
            SpellId = spell,
        };

    /// <summary>Creates a chat event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="sender">The entity that sent the message.</param>
    /// <param name="channel">The chat channel.</param>
    /// <param name="message">The message text.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Chat(ulong serverTick, EntityKey sender, ChatChannel channel, string message) =>
        new ChatRaised
        {
            ServerTick = serverTick,
            Subject = sender,
            Channel = channel,
            Message = message,
        };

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
        bool bought = true
    ) =>
        new ShopRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            Amount = amount,
            Price = totalPrice,
            Bought = bought,
            Item = item,
        };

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
        EntityKey leader = default
    ) =>
        new PartyRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            Target = leader,
            Change = change,
        };

    /// <summary>Creates a party-roster event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="leader">The leader's durable identity, or empty when the party dissolved.</param>
    /// <param name="members">The members in join order.</param>
    /// <returns>The event.</returns>
    public static ClientEvent PartyRoster(
        ulong serverTick,
        EntityKey leader,
        ImmutableArray<ClientPartyMember> members
    ) =>
        new PartyRosterRaised
        {
            ServerTick = serverTick,
            Subject = leader,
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
        ImmutableArray<ClientTradeOffer> partnerOffers
    ) =>
        new TradeUpdatedRaised
        {
            ServerTick = serverTick,
            Subject = self,
            Target = partner,
            Version = version,
            Change = change,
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
        new TradeRaised
        {
            ServerTick = serverTick,
            Subject = first,
            Target = second,
        };

    /// <summary>Creates an experience award event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that was awarded.</param>
    /// <param name="amount">The experience, negative for a correction.</param>
    /// <returns>The event.</returns>
    public static ClientEvent Experience(ulong serverTick, EntityKey entity, int amount) =>
        new ExperienceRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            Amount = amount,
        };

    /// <summary>Creates a level-up event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that gained the level.</param>
    /// <param name="level">The new level.</param>
    /// <returns>The event.</returns>
    public static ClientEvent LevelUp(ulong serverTick, EntityKey entity, int level) =>
        new LevelUpRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            Amount = level,
        };

    /// <summary>Creates a command-rejected event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity whose command was rejected.</param>
    /// <param name="reason">The structured rejection reason.</param>
    /// <param name="textKey">The localization key of a game's own refusal.</param>
    /// <returns>The event.</returns>
    public static ClientEvent CommandRejected(
        ulong serverTick,
        EntityKey entity,
        CommandRejectionReason reason,
        string? textKey = null
    ) =>
        new CommandRejectedRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            Reason = reason,
            Message = textKey,
        };

    /// <summary>Creates an entity-moved event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that moved.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EntityMoved(ulong serverTick, EntityKey entity) =>
        new EntityMovedRaised { ServerTick = serverTick, Subject = entity };

    /// <summary>Creates an entity-died event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that died.</param>
    /// <param name="killer">The entity that killed it, or <see cref="EntityKey.Empty"/>.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EntityDied(ulong serverTick, EntityKey entity, EntityKey killer) =>
        new EntityDiedRaised
        {
            ServerTick = serverTick,
            Subject = entity,
            Target = killer,
        };

    /// <summary>Creates an entity-spawned event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that appeared.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EntitySpawned(ulong serverTick, EntityKey entity) =>
        new EntitySpawnedRaised { ServerTick = serverTick, Subject = entity };

    /// <summary>Creates an entity-despawned event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that left.</param>
    /// <returns>The event.</returns>
    public static ClientEvent EntityDespawned(ulong serverTick, EntityKey entity) =>
        new EntityDespawnedRaised { ServerTick = serverTick, Subject = entity };

    /// <summary>Creates a replica-reset event.</summary>
    /// <param name="serverTick">The authoritative tick of the keyframe.</param>
    /// <returns>The event.</returns>
    /// <remarks>
    /// Published once per keyframe that replaces a non-empty live set, before the spawns of the new set.
    /// The subject is empty: the reset is about the whole replica, not one entity.
    /// </remarks>
    public static ClientEvent ReplicaReset(ulong serverTick) => new ReplicaResetRaised { ServerTick = serverTick };
}

/// <summary>One entity damaged another.</summary>
public sealed record DamageRaised : ClientEvent
{
    /// <summary>The damage taken, or the amount healed.</summary>
    public int DamageAmount { get; init; }

    /// <summary>How much of the damage a shield absorbed.</summary>
    public int ShieldAbsorbed { get; init; }

    /// <summary>How the hit landed.</summary>
    public HitOutcome Outcome { get; init; }

    /// <summary>What did it.</summary>
    public DamageSource Source { get; init; }
}

/// <summary>A chat message arrived.</summary>
public sealed record ChatRaised : ClientEvent
{
    /// <summary>The chat channel.</summary>
    public ChatChannel Channel { get; init; }

    /// <summary>The chat text.</summary>
    public string? Message { get; init; }

    /// <summary>The command word of a chat line's channel, or empty.</summary>
    public string Command { get; init; } = string.Empty;

    /// <summary>The name of a chat line's writer as the server has it.</summary>
    public string FromName { get; init; } = string.Empty;

    /// <summary>The name of a private line's recipient.</summary>
    public string ToName { get; init; } = string.Empty;
}

/// <summary>A shop transaction completed.</summary>
public sealed record ShopRaised : ClientEvent
{
    /// <summary>The number of items.</summary>
    public int Amount { get; init; }

    /// <summary>The total price paid or received.</summary>
    public int Price { get; init; }

    /// <summary>The item that changed hands.</summary>
    public ContentId<ItemDefinition> Item { get; init; }

    /// <summary>Whether the local entity bought rather than sold.</summary>
    public bool Bought { get; init; }
}

/// <summary>A party membership changed.</summary>
public sealed record PartyRaised : ClientEvent
{
    /// <summary>The kind of change.</summary>
    public PartyChangeKind Change { get; init; }
}

/// <summary>A trade completed.</summary>
public sealed record TradeRaised : ClientEvent;

/// <summary>An entity gained a level.</summary>
public sealed record LevelUpRaised : ClientEvent
{
    /// <summary>The new level.</summary>
    public int Amount { get; init; }
}

/// <summary>The server rejected a command this client sent.</summary>
public sealed record CommandRejectedRaised : ClientEvent
{
    /// <summary>The structured rejection reason.</summary>
    public CommandRejectionReason Reason { get; init; }

    /// <summary>The localization key of a game's own refusal, or <see langword="null"/>.</summary>
    public string? Message { get; init; }
}

/// <summary>An entity changed tile.</summary>
public sealed record EntityMovedRaised : ClientEvent;

/// <summary>An entity died.</summary>
public sealed record EntityDiedRaised : ClientEvent;

/// <summary>An entity appeared in the replica.</summary>
public sealed record EntitySpawnedRaised : ClientEvent;

/// <summary>An entity left the replica.</summary>
public sealed record EntityDespawnedRaised : ClientEvent;

/// <summary>A keyframe replaced the replica's live set; rebuild per-entity UI state.</summary>
public sealed record ReplicaResetRaised : ClientEvent;

/// <summary>An entity was awarded experience.</summary>
public sealed record ExperienceRaised : ClientEvent
{
    /// <summary>The experience awarded, negative for a correction.</summary>
    public int Amount { get; init; }
}

/// <summary>A shop opened for the local player.</summary>
public sealed record ShopOpenedRaised : ClientEvent
{
    /// <summary>The shop.</summary>
    public ContentId<ShopDefinition> ShopId { get; init; }
}

/// <summary>The server closed the local player's shop.</summary>
public sealed record ShopClosedRaised : ClientEvent;

/// <summary>What another player leaves open, after the local player looked.</summary>
public sealed record PlayerInspectedRaised : ClientEvent
{
    /// <summary>What was seen.</summary>
    public InspectionNotice? Seen { get; init; }
}

/// <summary>The local player's open bank, sent on opening and after every change.</summary>
public sealed record BankShownRaised : ClientEvent
{
    /// <summary>The bank and what it holds.</summary>
    public BankShownEvent? Bank { get; init; }
}

/// <summary>The server closed the local player's bank.</summary>
public sealed record BankClosedRaised : ClientEvent;

/// <summary>A crafting place opened for the local player.</summary>
public sealed record CraftingOpenedRaised : ClientEvent
{
    /// <summary>The crafting place.</summary>
    public ContentId<CraftingStationDefinition> StationId { get; init; }
}

/// <summary>The server closed the local player's crafting place.</summary>
public sealed record CraftingClosedRaised : ClientEvent;

/// <summary>The local player learned a recipe.</summary>
public sealed record RecipeLearnedRaised : ClientEvent
{
    /// <summary>The recipe.</summary>
    public ContentId<RecipeDefinition> RecipeId { get; init; }
}

/// <summary>The server said whether the local player may make a recipe.</summary>
public sealed record RecipeCheckedRaised : ClientEvent
{
    /// <summary>The recipe.</summary>
    public ContentId<RecipeDefinition> RecipeId { get; init; }

    /// <summary>Whether the player meets what the recipe requires.</summary>
    public bool Allowed { get; init; }
}

/// <summary>The local player made a recipe.</summary>
public sealed record CraftedRaised : ClientEvent
{
    /// <summary>The recipe.</summary>
    public ContentId<RecipeDefinition> RecipeId { get; init; }
}

/// <summary>The local player's attempt at a recipe did not succeed.</summary>
public sealed record CraftFailedRaised : ClientEvent
{
    /// <summary>The recipe.</summary>
    public ContentId<RecipeDefinition> RecipeId { get; init; }
}

/// <summary>The local player reached a new level of a profession.</summary>
public sealed record ProfessionLevelRaised : ClientEvent
{
    /// <summary>The profession.</summary>
    public ContentId<ProfessionDefinition> ProfessionId { get; init; }

    /// <summary>The new level.</summary>
    public int Level { get; init; }
}

/// <summary>The local player gathered something.</summary>
public sealed record GatheredRaised : ClientEvent
{
    /// <summary>The item received, or empty when nothing was found.</summary>
    public ContentId<ItemDefinition> ItemId { get; init; }

    /// <summary>How many items arrived.</summary>
    public int Amount { get; init; }
}

/// <summary>A dialogue node is shown to the local player.</summary>
public sealed record DialogueShownRaised : ClientEvent
{
    /// <summary>The speaker NPC.</summary>
    public ContentId<NpcDefinition> SpeakerId { get; init; }

    /// <summary>The conversation, or empty for a single line.</summary>
    public ContentId<DialogueDefinition> DialogueId { get; init; }

    /// <summary>The node index.</summary>
    public int Node { get; init; }

    /// <summary>The offered-choices bitmask.</summary>
    public int Choices { get; init; }
}

/// <summary>The local player's dialogue closed.</summary>
public sealed record DialogueClosedRaised : ClientEvent;

/// <summary>The party roster, with member names and vitals, was pushed.</summary>
public sealed record PartyRosterRaised : ClientEvent
{
    /// <summary>The members in join order.</summary>
    public ImmutableArray<ClientPartyMember> PartyMembers { get; init; }
}

/// <summary>The visible state of an open trade changed.</summary>
public sealed record TradeUpdatedRaised : ClientEvent
{
    /// <summary>The offer version.</summary>
    public int Version { get; init; }

    /// <summary>The kind of visible change.</summary>
    public TradeChangeKind Change { get; init; }

    /// <summary>Whether the local player confirmed the version.</summary>
    public bool OwnConfirmed { get; init; }

    /// <summary>Whether the partner confirmed the version.</summary>
    public bool PartnerConfirmed { get; init; }

    /// <summary>The local player's offers.</summary>
    public ImmutableArray<ClientTradeOffer> OwnOffers { get; init; }

    /// <summary>The partner's offers.</summary>
    public ImmutableArray<ClientTradeOffer> PartnerOffers { get; init; }
}

/// <summary>A weapon was swung or shot with nobody under it.</summary>
public sealed record SwungRaised : ClientEvent;

/// <summary>A spell was started, cast, interrupted or learned.</summary>
public sealed record SpellRaised : ClientEvent
{
    /// <summary>The spell.</summary>
    public Guid SpellId { get; init; }

    /// <summary>What happened.</summary>
    public SpellEventKind Kind { get; init; }
}

/// <summary>A map event showed or played something.</summary>
public sealed record EventCueRaised : ClientEvent
{
    /// <summary>The event identity.</summary>
    public Guid EventId { get; init; }

    /// <summary>The page that runs.</summary>
    public int Page { get; init; }

    /// <summary>The step of the compiled page.</summary>
    public int Step { get; init; }

    /// <summary>The values of the text codes in the words of the command.</summary>
    public ImmutableArray<string> TextValues { get; init; }

    /// <summary>The command a cue names, or <see langword="null"/> when the content does not have it.</summary>
    /// <param name="content">The loaded content.</param>
    /// <returns>The command.</returns>
    public EventCommand? CueCommand(ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (
            !content.Definitions.Events.TryGet(new ContentId<EventDefinition>(EventId), out var definition)
            || (uint)Page >= (uint)definition.Pages.Length
        )
        {
            return null;
        }

        var program = EventProgram.Compile(definition.Pages[Page].Commands, content.Definitions.Events);
        return (uint)Step < (uint)program.Length ? program[Step].Command : null;
    }
}

/// <summary>A visual effect to show.</summary>
public sealed record VisualCueRaised : ClientEvent
{
    /// <summary>The visual effect.</summary>
    public ContentId<VisualEffectDefinition> Visual { get; init; }

    /// <summary>Where the effect happens.</summary>
    public WorldPosition At { get; init; }

    /// <summary>Whether the cue waits for the swing of its source to land.</summary>
    public bool OnBlow { get; init; }

    /// <summary>Whether the cue is the swing of a weapon.</summary>
    public bool Swing { get; init; }
}

/// <summary>A character picked something up.</summary>
public sealed record PickUpRaised : ClientEvent;

/// <summary>The marks of the player's map arrived.</summary>
public sealed record MapMarksRaised : ClientEvent
{
    /// <summary>The map.</summary>
    public MapId Map { get; init; }

    /// <summary>The marks, which replace the earlier ones.</summary>
    public ImmutableArray<MapMark> Marks { get; init; }
}

/// <summary>The server told what the character has explored of a map.</summary>
public sealed record MapExploredRaised : ClientEvent
{
    /// <summary>The map.</summary>
    public MapId Map { get; init; }

    /// <summary>The explored chunks.</summary>
    public ImmutableArray<ExploredChunk> Chunks { get; init; }
}

/// <summary>A module asks for a sound, because of an event of its own.</summary>
public sealed record SoundRaised : ClientEvent
{
    /// <summary>The sound asset to play.</summary>
    public required AssetId Sound { get; init; }
}
