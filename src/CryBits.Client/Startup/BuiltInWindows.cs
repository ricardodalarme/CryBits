using CryBits.Client.Bank;
using CryBits.Client.Chat;
using CryBits.Client.Combat;
using CryBits.Client.Crafting;
using CryBits.Client.Cutscenes;
using CryBits.Client.Dialogues;
using CryBits.Client.Events;
using CryBits.Client.Hotbar;
using CryBits.Client.Hud;
using CryBits.Client.Inventory;
using CryBits.Client.Maps;
using CryBits.Client.Menus;
using CryBits.Client.Modules;
using CryBits.Client.Party;
using CryBits.Client.Progression;
using CryBits.Client.Quests;
using CryBits.Client.Screens;
using CryBits.Client.Screens.KeyBindings;
using CryBits.Client.Screens.Settings;
using CryBits.Client.Shops;
using CryBits.Client.Social;
using CryBits.Client.Spells;
using CryBits.Client.Statuses;
using CryBits.Client.Trade;
using CryBits.Client.World;
using CryBits.Content.Definitions.Combat;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Client.Startup;

/// <summary>
/// The engine's windows: one line each. Their order is the order they read keys in, so whoever takes the
/// whole keyboard comes before whoever would use the same key.
/// </summary>
public sealed class BuiltInWindows : IClientModule
{
    /// <summary>The client part of a game without modules of its own.</summary>
    public static ClientModel Alone() =>
        new GameBuilder().Add<RpgShared>().AddClient(new BuiltInWindows()).Build().Client();

    /// <inheritdoc />
    public void Configure(ClientBuilder client)
    {
        // Social first: the names players are known by are read when the party and trade states are made.
        client.Game.AddClient(new SocialClient());
        client.Game.AddClient(new PartyClient());
        client.Game.AddClient(new CombatClient());
        // Maps has no client module of its own: one in Maps would add a folder circle through Modules.
        // The fog count outlives the world, so a picture of it always sees a new number.
        var fog = new FogVersion();
        client
            .AddState(context => new MapMarkBook(context, fog))
            .HandleClientEvent<MapMarksRaised>((marks, context) => context.State<MapMarkBook>().ShowMarks(marks))
            .HandleClientEvent<MapExploredRaised>(
                (explored, context) => context.State<MapMarkBook>().ShowExplored(explored)
            );
        client.Game.AddClient(new ChatClient());
        client.Game.AddClient(new DialoguesClient());
        client.Game.AddClient(new InventoryClient());
        client.Game.AddClient(new ProgressionClient());
        client.Game.AddClient(new ShopsClient());
        client.Game.AddClient(new BankClient());
        client.Game.AddClient(new TradeClient());
        client.Game.AddClient(new CraftingClient());
        client.Game.AddClient(new GatheringClient());
        client.Game.AddClient(new ProfessionClient());
        client.Game.AddClient(new SpellsClient());
        client
            // Prediction reads a refusal before any handler; the screens show nothing for it.
            .HandleEvent<CommandRejectedEvent>(static (_, _) => { })
            .HandleEvent<MapMarks>(
                static (marks, events) =>
                    events.Publish(
                        MapMarksRaised.Create(
                            marks.Tick,
                            new MapId(marks.Map),
                            marks.Marks.IsDefault ? [] : marks.Marks
                        )
                    )
            )
            .HandleEvent<MapExplored>(
                static (explored, events) =>
                    events.Publish(MapExploredRaised.Create(new MapId(explored.Map), explored.Chunks))
            )
            .HandleEvent<VisualCueEvent>(
                static (cue, events) =>
                    events.Publish(
                        VisualCueRaised.Create(
                            (ulong)cue.Tick.Value,
                            events.KeyOf(cue.Entity),
                            cue.Visual,
                            cue.At,
                            events.KeyOf(cue.Source),
                            cue.OnBlow,
                            cue.Swing
                        )
                    )
            )
            .HandleEvent<AreaSpawnedEvent>(static (_, _) => { })
            .HandleEvent<AreaEffectEvent>(static (_, _) => { })
            .HandleEvent<Gameplay.Shared.Summons.SummonSpawnedEvent>(static (_, _) => { })
            .HandleEvent<Gameplay.Shared.Summons.SummonEndedEvent>(static (_, _) => { })
            .HandleClientEvent<ChatRaised>((chat, context) => context.Window<HudWindow>().Read(chat))
            .HandleClientEvent<SystemMessageRaised>((line, context) => context.Window<HudWindow>().Read(line))
            .HandleClientEvent<DamageRaised>((damage, context) => context.Window<HudWindow>().Read(damage))
            .HandleClientEvent<ExperienceRaised>((experience, context) => context.Window<HudWindow>().Read(experience))
            .HandleClientEvent<EntityDiedRaised>((died, context) => context.Window<HudWindow>().Read(died))
            .HandleClientEvent<ReplicaResetRaised>((_, context) => context.Window<HotbarWindow>().ResetFromReplica())
            .AddEventSound<SwungRaised>("rpg.swing", static (swung, self) => swung.Subject != self ? "swing" : null)
            .AddEventSound<DamageRaised>("rpg.damage", static (damage, self) =>
                damage.Target != self && damage.Subject != self
                    ? null
                    : damage.Outcome switch
                    {
                        HitOutcome.Miss or HitOutcome.Dodge => "miss",
                        HitOutcome.Block => "block",
                        HitOutcome.Absorbed => "shield",
                        HitOutcome.Immune => "immune",
                        HitOutcome.Heal => "heal",
                        _ => damage.Target == self ? "hurt" : "hit",
                    }
            )
            .AddEventSound<EntityDiedRaised>("rpg.death", static (died, self) =>
                died.Subject == self ? "death" : "kill"
            )
            .AddEventSound<LevelUpRaised>("rpg.levelup", static (level, self) =>
                level.Subject == self ? "levelup" : null
            )
            .AddEventSound<ShopRaised>("rpg.shop", static (shop, self) => shop.Subject == self ? "coin" : null)
            .AddEventSound<BankShownRaised>("rpg.bank", static (bank, self) => bank.Subject == self ? "pickup" : null)
            .AddEventSound<CraftedRaised>("rpg.crafted", static (crafted, self) =>
                crafted.Subject == self ? "pickup" : null
            )
            .AddEventSound<RecipeLearnedRaised>("rpg.recipe_learned", static (recipe, self) =>
                recipe.Subject == self ? "levelup" : null
            )
            .AddEventSound<GatheredRaised>("rpg.gathered", static (gathered, self) =>
                gathered.Subject == self ? "pickup" : null
            )
            .AddEventSound<ProfessionLevelRaised>("rpg.profession_level", static (profession, self) =>
                profession.Subject == self ? "levelup" : null
            )
            .AddWindow("rpg.cutscene", context => new CutsceneWindow(context))
            .AddWindow("rpg.menus", context => new MenusWindow(context))
            .AddWindow("rpg.combat_log", context => new CombatLogWindow(context))
            .AddWindow("rpg.statuses", context => new StatusesWindow(context))
            .AddWindow("rpg.target", context => new TargetWindow(context))
            .AddWindow("rpg.boss", context => new BossWindow(context))
            .AddWindow("rpg.settings", context => new SettingsWindow(context))
            .AddWindow("rpg.dialogue", context => new DialogueWindow(context))
            .AddWindow("rpg.key_bindings", context => new KeyBindingsWindow(context))
            // Before the heads-up display, so Enter in the profile's box does not open the chat.
            .AddWindow("rpg.profile", context => new ProfileWindow(context, new ProfileTarget(context)))
            .AddWindow("rpg.emotes", context => new EmoteWindow(context))
            // Before the heads-up display, so Enter in the map's boxes does not open the chat.
            .AddWindow("rpg.map", context => new MapWindow(context))
            // Before the HUD, which opens the chat on Enter: a bank's search box keeps that key.
            .AddWindow("rpg.bank", context => new BankWindow(context))
            .AddWindow("rpg.crafting", context => new CraftingWindow(context))
            .AddWindow("rpg.hud", context => new HudWindow(context))
            .AddWindow("rpg.quests", context => new QuestsWindow(context))
            .AddWindow("rpg.spell_book", context => new SpellBookWindow(context))
            .AddWindow("rpg.cast_bar", context => new CastBarWindow(context))
            .AddWindow("rpg.party", context => new PartyWindow(context))
            .AddWindow("rpg.trade", context => new TradeWindow(context))
            .AddWindow("rpg.inventory", context => new InventoryWindow(context))
            .AddWindow("rpg.character", context => new CharacterWindow(context))
            .AddWindow("rpg.shop", context => new ShopWindow(context))
            .AddWindow("rpg.hotbar", context => new HotbarWindow(context))
            .AddWindow("rpg.minimap", context => new MinimapWindow(context));
    }

    // The profile asks only for the targeted player's key, so it never names the combat feature.
    private sealed class ProfileTarget(ScreenContext context) : ITargetedPlayer
    {
        public EntityKey Key =>
            context.State<PlayerTarget>() is { Entity: { Kind: EntityKind.Player } target }
                ? target.Key
                : EntityKey.Empty;
    }
}
