using CryBits.Client.Combat;
using CryBits.Client.Dialogues;
using CryBits.Client.Equipment;
using CryBits.Client.Hotbar;
using CryBits.Client.Inventory;
using CryBits.Client.Maps;
using CryBits.Client.Party;
using CryBits.Client.Progression;
using CryBits.Client.Quests;
using CryBits.Client.Shops;
using CryBits.Client.Spells;
using CryBits.Client.Statuses;
using CryBits.Client.Trade;
using CryBits.Client.Events;
using CryBits.Contracts.Spells;
using CryBits.Client.Modules;
using CryBits.Client.Screens.Hud;
using CryBits.Client.Screens.KeyBindings;
using CryBits.Client.Screens.Menus;
using CryBits.Client.Screens.Settings;
using CryBits.Contracts.Modules;

namespace CryBits.Client.Screens;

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
    public void Configure(ClientBuilder client) => client
        .HandleEvent<SpellEvent>(static (spell, events) => events.Publish(ClientEvent.Spell(
            (ulong)spell.Tick.Value,
            events.KeyOf(spell.Caster),
            events.KeyOf(spell.Target),
            spell.SpellId.Value,
            spell.Kind)))
        .AddWindow("rpg.menus", context => new MenusWindow(context))
        .AddWindow("rpg.combat_log", context => new CombatLogWindow(context))
        .AddWindow("rpg.statuses", context => new StatusesWindow(context))
        .AddWindow("rpg.target", context => new TargetWindow(context))
        .AddWindow("rpg.boss", context => new BossWindow(context))
        .AddWindow("rpg.settings", context => new SettingsWindow(context))
        .AddWindow("rpg.dialogue", context => new DialogueWindow(context))
        .AddWindow("rpg.key_bindings", context => new KeyBindingsWindow(context))
        // Before the heads-up display, so Enter in the map's boxes does not open the chat.
        .AddWindow("rpg.map", context => new MapWindow(context))
        .AddWindow("rpg.hud", context => new HudWindow(context))
        .AddWindow("rpg.quests", context => new QuestsWindow(context))
        .AddWindow("rpg.spell_book", context => new SpellBookWindow(context))
        .AddWindow("rpg.cast_bar", context => new CastBarWindow(context))
        .AddWindow("rpg.party", context => new PartyWindow(context))
        .AddWindow("rpg.trade", context => new TradeWindow(context))
        .AddWindow("rpg.inventory", context => new InventoryWindow(context))
        .AddWindow("rpg.equipment", context => new EquipmentWindow(context))
        .AddWindow("rpg.character", context => new CharacterWindow(context))
        .AddWindow("rpg.shop", context => new ShopWindow(context))
        .AddWindow("rpg.hotbar", context => new HotbarWindow(context))
        .AddWindow("rpg.minimap", context => new MinimapWindow(context));
}
