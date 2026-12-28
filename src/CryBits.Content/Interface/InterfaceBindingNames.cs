using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace CryBits.Content.Interface;

/// <summary>
/// The built-in names a Gum widget may bind to.
/// </summary>
/// <remarks>
/// This is the shared exported vocabulary the content check uses and tools read. The client registers
/// implementations of these names; a test keeps the two lists equal. Modules may add names at run time,
/// and the client's own registry remains the authority for what is actually bound.
/// </remarks>
public static class InterfaceBindingNames
{
    /// <summary>The built-in ValueName text names.</summary>
    public static readonly ImmutableArray<string> Values =
    [
        "bank.account",
        "bank.amount",
        "bank.buy_tab",
        "bank.deposit",
        "bank.mine",
        "bank.money",
        "bank.search",
        "bank.sort",
        "bank.status",
        "bank.tab",
        "bank.withdraw",
        "boss.health",
        "boss.health_percent",
        "boss.name",
        "boss.phase",
        "casting.label",
        "casting.percent",
        "character.summary",
        "chat.log",
        "client.class_info",
        "client.status",
        "combat.log",
        "combat.log.filter",
        "combat.log.hint",
        "combat.log.numbers",
        "combat.log.title",
        "crafting.chosen",
        "crafting.less",
        "crafting.make",
        "crafting.more",
        "crafting.ready",
        "crafting.search",
        "crafting.status",
        "crafting.title",
        "cutscene.hint",
        "cutscene.line",
        "cutscene.skip",
        "cutscene.speaker",
        "dialogue.speaker",
        "dialogue.status",
        "dialogue.text",
        "emotes.hint",
        "emotes.title",
        "equipment.status",
        "game.hint",
        "game.notice",
        "hotbar.status",
        "hud.bank_title",
        "hud.character_button",
        "hud.chat_placeholder",
        "hud.dialogue_leave",
        "hud.emotes_button",
        "hud.equipment_title",
        "hud.help",
        "hud.hotbar_title",
        "hud.inspect_button",
        "hud.inventory_button",
        "hud.inventory_title",
        "hud.keybindings_next",
        "hud.keybindings_prev",
        "hud.keybindings_reset",
        "hud.party_button",
        "hud.profile_button",
        "hud.quest_log_title",
        "hud.settings_button",
        "hud.settings_effects",
        "hud.settings_flashing",
        "hud.settings_keys",
        "hud.settings_mute",
        "hud.settings_scale",
        "hud.settings_shake",
        "hud.settings_weather",
        "hud.shop_title",
        "hud.spells_bind",
        "hud.spells_button",
        "hud.spells_cast",
        "hud.target_title",
        "hud.trade_button",
        "inventory.filter",
        "inventory.status",
        "keybindings.page",
        "keybindings.status",
        "keybindings.title",
        "map.coords",
        "map.hint",
        "map.more",
        "map.name",
        "map.note_add",
        "map.note_box",
        "map.note_remove",
        "map.search_box",
        "minimap.shape",
        "party.members_title",
        "party.nearby_title",
        "party.status",
        "party.title",
        "player.agility",
        "player.combat_seconds",
        "player.endurance",
        "player.experience",
        "player.experience_percent",
        "player.gold",
        "player.health",
        "player.health_percent",
        "player.intelligence",
        "player.mana",
        "player.mana_percent",
        "player.stat_points",
        "player.strength",
        "player.title",
        "player.will",
        "profile.about",
        "profile.about_label",
        "profile.detail",
        "profile.equipment_button",
        "profile.level_button",
        "profile.save_button",
        "profile.title",
        "quest.log",
        "quest.log.status",
        "quest.tracker",
        "screen.account.back",
        "screen.account.change",
        "screen.account.confirm",
        "screen.account.current",
        "screen.account.delete",
        "screen.account.delete_hint",
        "screen.account.delete_password",
        "screen.account.password",
        "screen.account.title",
        "screen.characters.account",
        "screen.characters.class",
        "screen.characters.create",
        "screen.characters.delete",
        "screen.characters.logout",
        "screen.characters.look",
        "screen.characters.name",
        "screen.characters.new_title",
        "screen.characters.play",
        "screen.characters.title",
        "screen.login.login",
        "screen.login.password",
        "screen.login.recover",
        "screen.login.register",
        "screen.login.title",
        "screen.login.username",
        "screen.recover.back",
        "screen.recover.code",
        "screen.recover.confirm",
        "screen.recover.password",
        "screen.recover.submit",
        "screen.recover.title",
        "screen.recover.username",
        "screen.register.back",
        "screen.register.confirm",
        "screen.register.create",
        "screen.register.password",
        "screen.register.title",
        "screen.register.username",
        "settings.ambient",
        "settings.effects",
        "settings.flashing",
        "settings.minimap_shape",
        "settings.minimap_zoom",
        "settings.music",
        "settings.mute",
        "settings.scale",
        "settings.shake",
        "settings.sound",
        "settings.status",
        "settings.title",
        "settings.volume",
        "settings.weather",
        "shop.filter",
        "shop.status",
        "spells.detail",
        "spells.hint",
        "spells.title",
        "target.health",
        "target.health_percent",
        "target.level",
        "target.name",
        "trade.bag_title",
        "trade.nearby_title",
        "trade.status",
        "trade.their_title",
        "trade.title",
        "trade.your_title",
    ];

    /// <summary>The built-in ValueName progress-bar names, from 0 to 100.</summary>
    public static readonly ImmutableArray<string> Percents =
    [
        "boss.health_percent",
        "casting.percent",
        "player.experience_percent",
        "player.health_percent",
        "player.mana_percent",
        "target.health_percent",
    ];

    /// <summary>The built-in VisibleName flag names.</summary>
    public static readonly ImmutableArray<string> VisibleFlags =
    [
        "bank.buy.visible",
        "bank.mine.open",
        "bank.shared.open",
        "bank.shared.visible",
        "bank.tabs.visible",
        "bank.waiting",
        "boss.visible",
        "casting.visible",
        "character.sheet",
        "crafting.waiting",
        "cutscene.can_skip",
        "cutscene.talking",
        "dialogue.can_leave",
        "dialogue.visible",
        "dialogue.waiting",
        "emotes.available",
        "equipment.waiting",
        "hotbar.waiting",
        "inventory.waiting",
        "keybindings.waiting",
        "map.more.visible",
        "minimap.visible",
        "party.waiting",
        "player.can_spend",
        "player.in_combat",
        "player.statuses_visible",
        "profile.own",
        "quest.tracker.visible",
        "shop.waiting",
        "target.is_player",
        "target.statuses_visible",
        "target.visible",
        "trade.waiting",
        "window.bank",
        "window.character",
        "window.combat_log",
        "window.crafting",
        "window.emotes",
        "window.inventory",
        "window.key_bindings",
        "window.map",
        "window.party",
        "window.profile",
        "window.quest_log",
        "window.settings",
        "window.shop",
        "window.spells",
        "window.trade",
    ];

    /// <summary>The built-in ActionName names.</summary>
    public static readonly ImmutableArray<string> Actions =
    [
        "client.change_password",
        "client.create_character",
        "client.delete_account",
        "client.delete_character",
        "client.login",
        "client.logout",
        "client.play",
        "client.recover",
        "client.register",
        "client.show_account",
        "client.show_characters",
        "client.show_login",
        "client.show_recover",
        "client.show_register",
        "rpg.bank_account",
        "rpg.bank_amount",
        "rpg.bank_buy_tab",
        "rpg.bank_clear",
        "rpg.bank_deposit",
        "rpg.bank_mine",
        "rpg.bank_sort",
        "rpg.bank_tab",
        "rpg.bank_withdraw",
        "rpg.bind_selected_spell",
        "rpg.cast_selected_spell",
        "rpg.close_bank",
        "rpg.close_combat_log",
        "rpg.close_crafting",
        "rpg.close_emotes",
        "rpg.close_inventory",
        "rpg.close_key_bindings",
        "rpg.close_map",
        "rpg.close_party",
        "rpg.close_profile",
        "rpg.close_quest_log",
        "rpg.close_settings",
        "rpg.close_shop",
        "rpg.close_spells",
        "rpg.close_trade",
        "rpg.combat_log_filter",
        "rpg.combat_small_numbers",
        "rpg.craft",
        "rpg.craft_less",
        "rpg.craft_more",
        "rpg.craft_ready",
        "rpg.cutscene_skip",
        "rpg.dialogue_leave",
        "rpg.key_bindings_cancel",
        "rpg.key_bindings_next",
        "rpg.key_bindings_prev",
        "rpg.key_bindings_reset",
        "rpg.map_more",
        "rpg.map_note_add",
        "rpg.map_note_remove",
        "rpg.minimap_shape",
        "rpg.minimap_zoom_in",
        "rpg.minimap_zoom_out",
        "rpg.open_key_bindings",
        "rpg.party_accept",
        "rpg.party_decline",
        "rpg.party_invite",
        "rpg.party_leave",
        "rpg.profile_equipment",
        "rpg.profile_level",
        "rpg.profile_save",
        "rpg.settings_ambient_down",
        "rpg.settings_ambient_up",
        "rpg.settings_effects",
        "rpg.settings_flashing",
        "rpg.settings_music_down",
        "rpg.settings_music_up",
        "rpg.settings_mute",
        "rpg.settings_scale",
        "rpg.settings_shake",
        "rpg.settings_sound_down",
        "rpg.settings_sound_up",
        "rpg.settings_volume_down",
        "rpg.settings_volume_up",
        "rpg.settings_weather",
        "rpg.spend_agility",
        "rpg.spend_endurance",
        "rpg.spend_intelligence",
        "rpg.spend_strength",
        "rpg.spend_will",
        "rpg.toggle_character",
        "rpg.toggle_combat_log",
        "rpg.toggle_crafting",
        "rpg.toggle_emotes",
        "rpg.toggle_inventory",
        "rpg.toggle_key_bindings",
        "rpg.toggle_map",
        "rpg.toggle_party",
        "rpg.toggle_profile",
        "rpg.toggle_quest_log",
        "rpg.toggle_settings",
        "rpg.toggle_spells",
        "rpg.toggle_trade",
        "rpg.trade_cancel",
        "rpg.trade_confirm",
        "rpg.trade_invite",
    ];

    /// <summary>The built-in ListName names.</summary>
    public static readonly ImmutableArray<string> Lists =
    [
        "bank.items",
        "bank.tab_icon",
        "character.stats",
        "chat.links",
        "chat.tabs",
        "client.characters",
        "client.classes",
        "client.looks",
        "crafting.materials",
        "crafting.recipes",
        "dialogue.choices",
        "emotes.list",
        "equipment.items",
        "hotbar.items",
        "inventory.items",
        "keybindings.actions",
        "map.places",
        "party.members",
        "party.nearby",
        "player.statuses",
        "player.vitals",
        "profile.gear",
        "shop.stock",
        "spells.list",
        "target.statuses",
        "trade.inventory",
        "trade.nearby",
        "trade.their_offers",
        "trade.your_offers",
    ];

    /// <summary>Whether a binding variable kind recognizes a name.</summary>
    /// <param name="variable">The Gum variable name, such as <c>ValueName</c> or <c>ActionName</c>.</param>
    /// <param name="name">The name used by the screen.</param>
    /// <returns><see langword="true"/> when the built-in vocabulary knows it for that variable.</returns>
    public static bool Knows(string variable, string name) =>
        variable switch
        {
            "ValueName" => Values.Contains(name, StringComparer.Ordinal)
                || Percents.Contains(name, StringComparer.Ordinal)
                || IsDynamicName(name, "value")
                || IsDynamicName(name, "percent"),
            "ActionName" => Actions.Contains(name, StringComparer.Ordinal) || IsDynamicAction(name),
            "VisibleName" => VisibleFlags.Contains(name, StringComparer.Ordinal) || IsDynamicName(name, "visible"),
            "ListName" => Lists.Contains(name, StringComparer.Ordinal),
            _ => false,
        };

    /// <summary>Returns whether a name is a content-defined vital binding such as <c>vital.stamina.percent</c>.</summary>
    /// <param name="name">The name used by the screen.</param>
    /// <param name="suffix">The binding suffix, such as <c>value</c>, <c>percent</c> or <c>visible</c>.</param>
    /// <returns><see langword="true"/> when the name has the shape <c>vital.&lt;key&gt;.&lt;suffix&gt;</c>.</returns>
    internal static bool IsDynamicName(string name, string suffix)
    {
        const string Prefix = "vital.";
        if (
            !name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith("." + suffix, StringComparison.Ordinal)
        )
        {
            return false;
        }

        var key = name[Prefix.Length..^(suffix.Length + 1)];
        return key.Length is > 0 and <= 32
            && key.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');
    }

    /// <summary>Returns whether a name is a content-defined filter action such as <c>rpg.filter_next</c>.</summary>
    /// <param name="name">The name used by the screen.</param>
    /// <returns><see langword="true"/> when the name is a dynamic action this client knows.</returns>
    internal static bool IsDynamicAction(string name) =>
        name
            is "rpg.inventory_filter_next"
                or "rpg.inventory_filter_prev"
                or "rpg.shop_filter_next"
                or "rpg.shop_filter_prev";

    /// <summary>Writes the exported vocabulary as deterministic JSON for documentation and tools.</summary>
    /// <returns>The JSON text.</returns>
    public static string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            Write(writer, "values", Values);
            Write(writer, "percents", Percents);
            Write(writer, "visible", VisibleFlags);
            Write(writer, "actions", Actions);
            Write(writer, "lists", Lists);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void Write(Utf8JsonWriter writer, string name, ImmutableArray<string> items)
    {
        writer.WriteStartArray(name);
        foreach (var item in items)
        {
            writer.WriteStringValue(item);
        }

        writer.WriteEndArray();
    }
}
