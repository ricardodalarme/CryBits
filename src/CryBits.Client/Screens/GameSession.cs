using CryBits.Client.Chat;
using CryBits.Client.Combat;
using CryBits.Client.Dialogues;
using CryBits.Client.Inventory;
using CryBits.Client.Maps;
using CryBits.Client.Party;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Shops;
using CryBits.Client.Trade;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Client.Screens;

/// <summary>
/// What the player knows about the world they are in: one state per feature. It is made on entering the world
/// and thrown away on leaving, so nothing has to be cleared by hand. Outside the world it is empty.
/// </summary>
/// <remarks>Windows read it and never keep it, because the next world has another one.</remarks>
public sealed class GameSession
{
    internal GameSession(ScreenContext context, int fogVersion = 0)
    {
        Names = new PlayerNames(context);
        Roster = new PartyRoster(context);
        Target = new PlayerTarget(context, Roster);
        Combat = new CombatState(context);
        Marks = new MapMarkBook(context, fogVersion);
        Shop = new ShopSession(context);
        Bank = new BankState(context);
        Crafting = new CraftingState(context);
        Gathering = new GatheringState(context);
        Party = new PartyState(context, Names);
        Trade = new TradeState(context, Names);
        Dialogue = new DialogueState(context);
        // What a trade holds is not there to craft with.
        Crafting.IsOffered = slot => Trade.Offers.Any(offer => offer.InventorySlot == slot);
        Parts = [Roster, Target, Combat, Marks, Shop, Bank, Crafting, Gathering, Party, Trade, Dialogue];
    }

    /// <summary>What the chat box remembers.</summary>
    public ChatMemory Chat { get; } = new();

    /// <summary>The names of the players met.</summary>
    public PlayerNames Names { get; }

    /// <summary>Who else is in the party.</summary>
    public PartyRoster Roster { get; }

    /// <summary>The targeted character when it is a player, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey TargetedPlayer =>
        Target.Entity is { Kind: EntityKind.Player } target ? target.Key : EntityKey.Empty;

    /// <summary>Who is targeted.</summary>
    public PlayerTarget Target { get; }

    /// <summary>Whether the player is fighting.</summary>
    public CombatState Combat { get; }

    /// <summary>What is marked and explored on the map.</summary>
    public MapMarkBook Marks { get; }

    /// <summary>The open shop.</summary>
    public ShopSession Shop { get; }

    /// <summary>The open bank.</summary>
    public BankState Bank { get; }

    /// <summary>The open crafting place.</summary>
    public CraftingState Crafting { get; }

    /// <summary>What gathering gave.</summary>
    public GatheringState Gathering { get; }

    /// <summary>The party window's roster, invitations and requests.</summary>
    public PartyState Party { get; }

    /// <summary>The open trade.</summary>
    public TradeState Trade { get; }

    /// <summary>The open conversation.</summary>
    public DialogueState Dialogue { get; }

    // In this order each frame: a part comes before the parts that read it.
    internal ScreenPart[] Parts { get; }
}
