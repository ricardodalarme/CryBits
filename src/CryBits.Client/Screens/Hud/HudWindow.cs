using CryBits.Core.Ids;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Shared;
using CryBits.Content.Rules;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using Gum.Forms.Controls;
using System.Globalization;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Screens.Hud;

/// <summary>
/// What is always on screen while playing: the character's bars, the chat box, the map name, the large
/// notices and whether the place is dangerous.
/// </summary>
public sealed class HudWindow(ScreenContext context) : ClientWindow(context)
{
    private readonly CombatState _combat = CombatState.Of(context);
    private bool _inDanger;
    private int? _minute;

    /// <summary>Sends a chat line.</summary>
    public void Say(string text)
    {
        if (SlashLine.TryRead(text, out var name, out _) && name == SlashLine.Help && SlashLine.IsCommand(Context.Content, text))
        {
            ShowHelp();
            return;
        }

        Context.Requests.Send(() => Context.Session.SendChatAsync(text));
    }

    // The game's commands that say what they do.
    private void ShowHelp()
    {
        var listed = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in Context.Content.Definitions.Events.All)
        {
            foreach (var page in definition.Pages)
            {
                if (page.Trigger == EventTrigger.ChatCommand && !page.Help.IsEmpty)
                {
                    var values = string.Concat(page.Values.Select(static value => $" <{value}>"));
                    listed[page.About] = $"/{page.About}{values} - {Context.Texts.Text(page.Help)}";
                }
            }
        }

        foreach (var line in listed.Values)
        {
            Context.Log.Add(line);
        }
    }

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        TextBox chat = keys.Ui.TextBox("ChatBox");
        if (chat.IsFocused)
        {
            if (keys.Pressed(Keys.Enter) || keys.Pressed(Keys.Escape))
            {
                if (keys.Pressed(Keys.Enter) && !string.IsNullOrWhiteSpace(chat.Text))
                {
                    Say(chat.Text);
                }

                chat.Text = string.Empty;
                chat.IsFocused = false;
            }

            return true;
        }

        if (keys.WasPressed(InputAction.Chat) || keys.Pressed(Keys.Enter))
        {
            chat.IsFocused = true;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        var self = Context.Player.Key;
        switch (raised.Kind)
        {
            case ClientEventKind.Chat when raised.Channel == ChatChannel.System:
                Context.Log.Add(raised.Message ?? string.Empty);
                // A boss refusing its loot would be missed among the hits.
                if (IsBoss(raised.Subject))
                {
                    Context.Log.Announce(raised.Message ?? string.Empty);
                }

                break;
            case ClientEventKind.Chat:
                Context.Log.Add(raised.Subject == self
                    ? Context.Texts.Format("ui.chat.you", "You: {0}", raised.Message ?? string.Empty)
                    : Context.Texts.Format(
                        "ui.chat.other",
                        "{0}: {1}",
                        Context.Names.Of(raised.Subject),
                        raised.Message ?? string.Empty));
                // What a boss shouts is a warning, so it is not left to scroll away with the hits.
                if (IsBoss(raised.Subject))
                {
                    Context.Log.Announce(raised.Message ?? string.Empty);
                }

                break;
            case ClientEventKind.Damage when (HitOutcome)raised.Detail != HitOutcome.Heal:
                var plain = (HitOutcome)raised.Detail is HitOutcome.Normal or HitOutcome.Critical;
                if (raised.Subject == self && raised.Target != self)
                {
                    Context.Log.Add(plain
                        ? Context.Texts.Format("ui.chat.hit_dealt", "You hit {0} for {1}.", Context.Names.Of(raised.Target), raised.Amount)
                        : HitText.Of(Context, raised));
                }
                else if (raised.Target == self)
                {
                    Context.Log.Add(plain
                        ? Context.Texts.Format("ui.chat.hit_taken", "{0} hits you for {1}.", Context.Names.Of(raised.Subject), raised.Amount)
                        : HitText.Of(Context, raised));
                }

                break;
            case ClientEventKind.Experience when raised.Subject == self:
                Context.Log.Add(Context.Texts.Format("ui.chat.experience", "You gain {0} experience.", raised.Amount));
                break;
            case ClientEventKind.EntityDied when raised.Subject == self:
                Context.Log.Add(Context.Texts.Local("ui.chat.defeated", "You were defeated."));
                Context.Log.Announce(DeathNotice(), 6);
                break;
        }
    }

    private bool IsBoss(EntityKey speaker) =>
        Context.World.TryGet(speaker, out var entity)
        && entity.Npc is { } npc
        && Context.Content.Definitions.Npcs.TryGet(npc, out var definition)
        && definition.Boss;

    // Told at the moment of death, while the client still shows the map the character died on.
    private string DeathNotice()
    {
        var defeated = Context.Texts.Local("ui.chat.defeated", "You were defeated.");
        if (Context.Self?.Profile is not { } profile
            || !Context.Content.Definitions.Classes.TryGet(profile.Class, out var characterClass))
        {
            return defeated;
        }

        var map = Context.Content.Maps.TryGet(Context.World.CurrentMap, out MapContent? found) ? found.Definition : null;
        var percent = DeathPenalty.Percent(
            Context.Content.Rules.Death, map, Context.Self.Progression?.Level ?? Context.Player.Level);
        var cost = percent > 0
            ? Context.Texts.Format("ui.death.cost", "You lose {0}% of this level's experience.", percent)
            : Context.Texts.Local("ui.death.free", "You lose no experience here.");
        var place = DeathPenalty.ReturnPlace(map, characterClass);
        return Context.Content.Maps.TryGet(place.Map, out MapContent? back)
            ? Context.Texts.Format(
                "ui.death.return",
                "{0}\n{1}\nYou wake up in {2}.",
                defeated,
                cost,
                Context.Texts.Text(back.Definition.Name))
            : defeated + "\n" + cost;
    }

    /// <summary>
    /// The localized name of the map the local player stands on, with the time of day when the game has a
    /// clock; empty before placement.
    /// </summary>
    public string MapName() =>
        !Context.World.CurrentMap.IsEmpty && Context.Content.Maps.TryGet(Context.World.CurrentMap, out MapContent? map)
            ? _minute is { } minute
                ? string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{Context.Texts.Text(map.Definition.Name)}  {minute / 60:00}:{minute % 60:00}")
                : Context.Texts.Text(map.Definition.Name)
            : string.Empty;

    /// <summary>Takes the time of day and tells the player when night falls or day breaks.</summary>
    /// <param name="minute">The minute of the game day, or <see langword="null"/> without a clock.</param>
    public void TellTime(int? minute)
    {
        if (_minute == minute)
        {
            return;
        }

        if (minute is { } now && _minute is { } before)
        {
            bool night = Context.Content.Rules.Clock.IsNight(now);
            if (night != Context.Content.Rules.Clock.IsNight(before))
            {
                Context.Log.Add(night
                    ? Context.Texts.Local("ui.clock.night", "Night falls.")
                    : Context.Texts.Local("ui.clock.day", "Day breaks."));
            }
        }

        _minute = minute;
        Context.Changed();
    }

    /// <summary>Announces a change between a dangerous and a safe place. A game without player combat shows nothing.</summary>
    /// <param name="map">The map the player is on, or <see langword="null"/> while none is loaded.</param>
    public void WatchDanger(MapContent? map)
    {
        if (map is null || Context.Self is not { } self)
        {
            return;
        }

        var definition = map.Definition;
        var danger = definition.FightRule == MapFightRule.Free
            || (definition.FightRule == MapFightRule.Game && Context.Content.Rules.FairPlay.PlayersCanFight);
        foreach (MapArea area in definition.Areas)
        {
            if (danger && area.Kind == MapAreaKind.Safe && area.Rect.Contains(self.Position.World))
            {
                danger = false;
            }
        }

        if (danger == _inDanger)
        {
            return;
        }

        _inDanger = danger;
        var text = danger
            ? Context.Texts.Local("ui.fight.danger", "Danger: players can attack you here")
            : Context.Texts.Local("ui.fight.safe", "Safe area");
        Context.Log.Add(text);
        Context.Log.Announce(text);
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        b.Values["player.title"] = () => Context.Texts.Format(
            "ui.hud.player_title",
            "{0}   level {1}",
            Context.Player.Name,
            Context.Self?.Progression?.Level ?? Context.Player.Level);
        b.Values["player.health"] = () => Context.Self is { } p
            ? Context.Texts.Format("ui.hud.health", "Health {0}/{1}", p.Vitals.Hp, p.Vitals.MaxHp)
            : Context.Texts.Local("ui.hud.health_label", "Health");
        b.Values["player.mana"] = () => Context.Self is { } p
            ? Context.Texts.Format("ui.hud.mana", "Mana {0}/{1}", p.Vitals.Mp, p.Vitals.MaxMp)
            : Context.Texts.Local("ui.hud.mana_label", "Mana");
        b.Percents["player.health_percent"] = () => Context.Self is { } p ? Percent(p.Vitals.Hp, p.Vitals.MaxHp) : 0;
        b.Percents["player.mana_percent"] = () => Context.Self is { } p ? Percent(p.Vitals.Mp, p.Vitals.MaxMp) : 0;
        b.Values["chat.log"] = Context.Log.Text;

        b.Values["map.name"] = MapName;
        b.Values["game.hint"] = () => string.Empty;
        b.Values["game.notice"] = () => Context.Log.Notice;
        b.Values["hud.chat_placeholder"] = () =>
            Context.Texts.Local("ui.hud.chat_placeholder", "Press Enter to chat");
        b.Values["hud.help"] = () => Context.Texts.Local(
            "ui.hud.help",
            "WASD move · Shift run · Space attack · F take · E talk");
        b.Lists["player.vitals"] = VitalRows;
        b.Flags["player.in_combat"] = () => _combat.InCombat;
        b.Values["player.combat_seconds"] = () => _combat.SecondsLeft is > 0 and var left
            ? Context.Texts.Format("ui.fight.in_combat", "In combat ({0}s)", left)
            : _inDanger ? Context.Texts.Local("ui.fight.danger_zone", "Danger zone") : string.Empty;
    }

    private static double Percent(long value, long maximum) =>
        maximum <= 0 ? 0 : Math.Clamp(100.0 * value / maximum, 0, 100);

    /// <inheritdoc />
    public override Func<string>? DynamicValue(string name) =>
        TryParseVitalName(name, "value", out var key)
            ? () => VitalText(key)
            : null;

    /// <inheritdoc />
    public override Func<double>? DynamicPercent(string name) =>
        TryParseVitalName(name, "percent", out var key)
            ? () => VitalPercent(key)
            : null;

    /// <inheritdoc />
    public override Func<bool>? DynamicFlag(string name) =>
        TryParseVitalName(name, "visible", out var key)
            ? () => TryVital(key, out _, out _)
            : null;

    private IReadOnlyList<ListEntry> VitalRows()
    {
        var all = Context.Content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        var rows = new List<ListEntry>(count);
        for (var index = 0; index < count; index++)
        {
            var key = all[index].Key;
            rows.Add(new ListEntry(
                VitalText(key),
                static () => { },
                Bar: new ListBar(VitalPercent(key), all[index].Color)));
        }

        return rows;
    }

    private string VitalText(string key)
    {
        if (!TryVital(key, out var definition, out var index) || definition is null)
        {
            return string.Empty;
        }

        var current = Context.Self?.CustomVitals?.Current(index) ?? 0;
        var maximum = Context.Self?.CustomVitals?.Maximum(index) ?? definition.Maximum;
        return Context.Texts.Format("ui.hud.vital", "{0} {1}/{2}", Context.Texts.Text(definition.Name), current, maximum);
    }

    private double VitalPercent(string key)
    {
        if (!TryVital(key, out var definition, out var index) || definition is null || Context.Self?.CustomVitals is not { } pools)
        {
            return 0;
        }

        var maximum = pools.Maximum(index);
        if (maximum <= 0)
        {
            return 0;
        }

        return Percent(pools.Current(index), maximum);
    }

    private bool TryVital(string key, out VitalDefinition? definition, out int index)
    {
        var all = Context.Content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        for (var candidate = 0; candidate < count; candidate++)
        {
            if (string.Equals(all[candidate].Key, key, StringComparison.Ordinal))
            {
                definition = all[candidate];
                index = candidate;
                return true;
            }
        }

        definition = null;
        index = -1;
        return false;
    }

    private static bool TryParseVitalName(string name, string suffix, out string key)
    {
        const string Prefix = "vital.";
        if (name.StartsWith(Prefix, StringComparison.Ordinal)
            && name.EndsWith("." + suffix, StringComparison.Ordinal))
        {
            key = name[Prefix.Length..^(suffix.Length + 1)];
            if (key.Length is > 0 and <= 32)
            {
                return true;
            }
        }

        key = string.Empty;
        return false;
    }
}
