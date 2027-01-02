using CryBits.Client.Chat;
using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Progression;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Vitals;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Hud;

/// <summary>
/// What is always on screen while playing: the character's bars, the chat box, the map name, the large
/// notices and whether the place is dangerous.
/// </summary>
public sealed class HudWindow(ScreenContext context) : ClientWindow(context)
{
    private CombatState Combat => Context.State<CombatState>();
    private bool _inDanger;
    private ChatMemory? _typing;
    private int? _minute;

    private ChatInput Input => Context.Shared(static context => new ChatInput(context));

    /// <summary>Sends a chat line.</summary>
    public void Say(string text) => Input.Say(text);

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        var chat = keys.Ui.TextBox("ChatBox");
        // The box outlives the character: what was left unsent in it is not the next one's.
        if (_typing != Context.State<ChatMemory>())
        {
            _typing = Context.State<ChatMemory>();
            chat.Text = string.Empty;
            chat.IsFocused = false;
        }

        if (chat.IsFocused)
        {
            Input.Read(keys, chat);
            return true;
        }

        if (keys.WasPressed(InputAction.Chat) || keys.Pressed(Keys.Enter))
        {
            Input.Open(chat);
            return true;
        }

        // A link asked for from the bag: the box opens with it.
        if (Input.Pending)
        {
            Input.Open(chat);
            return true;
        }

        return false;
    }

    internal void Read(ChatRaised chat) => Heard(chat);

    internal void Read(SystemMessageRaised line)
    {
        Context.State<ChatLog>().Add(line.Message);
        if (IsBoss(line.Subject))
        {
            Context.State<ChatLog>().Announce(line.Message);
        }
    }

    internal void Read(DamageRaised damage)
    {
        if (damage.Outcome == HitOutcome.Heal)
        {
            return;
        }

        var self = Context.Player.Key;
        var plain = damage.Outcome is HitOutcome.Normal or HitOutcome.Critical;
        if (damage.Subject == self && damage.Target != self)
        {
            Context
                .State<ChatLog>()
                .Add(
                    plain
                        ? Context.Texts.Format(
                            "ui.chat.hit_dealt",
                            "You hit {0} for {1}.",
                            Context.Names.Of(damage.Target),
                            damage.DamageAmount
                        )
                        : HitText.Of(Context, damage)
                );
        }
        else if (damage.Target == self)
        {
            Context
                .State<ChatLog>()
                .Add(
                    plain
                        ? Context.Texts.Format(
                            "ui.chat.hit_taken",
                            "{0} hits you for {1}.",
                            Context.Names.Of(damage.Subject),
                            damage.DamageAmount
                        )
                        : HitText.Of(Context, damage)
                );
        }
    }

    internal void Read(ExperienceRaised experience)
    {
        if (experience.Subject == Context.Player.Key)
        {
            Context
                .State<ChatLog>()
                .Add(Context.Texts.Format("ui.chat.experience", "You gain {0} experience.", experience.Amount));
        }
    }

    internal void Read(EntityDiedRaised died)
    {
        if (died.Subject == Context.Player.Key)
        {
            Context.State<ChatLog>().Add(Context.Texts.Local("ui.chat.defeated", "You were defeated."));
            Context.State<ChatLog>().Announce(DeathNotice(), 6);
        }
    }

    private void Heard(in ChatRaised raised)
    {
        var message = ChatFormat.Words(
            Context,
            raised.Message ?? string.Empty,
            filtered: raised.Channel != ChatChannel.System
        );
        if (raised.Channel == ChatChannel.System)
        {
            Context.State<ChatLog>().Add(message);
        }
        else
        {
            var mine = raised.Subject == Context.Player.Key;
            var line = ChatFormat.Line(Context, raised, message, mine);
            var tab = raised.Channel == ChatChannel.Private ? ChatTab.Private : ChatTab.Talk;
            Context
                .State<ChatLog>()
                .Add(
                    tab,
                    line,
                    raised.Channel == ChatChannel.Private
                        ? ChatFormat.PrivateColor
                        : Context.Content.Rules.Chat.For(raised.Channel)?.Color ?? LookTint.White,
                    [
                        .. ChatText
                            .Parts(raised.Message ?? string.Empty)
                            .Select(static part => part.Item)
                            .Where(static item => item != Guid.Empty),
                    ]
                );
            if (raised.Channel == ChatChannel.Private)
            {
                var chat = Context.State<ChatMemory>();
                if (mine)
                {
                    chat.Partner = raised.ToName;
                }
                else
                {
                    chat.LastWhisperer = raised.FromName;
                    // Another player writing does not take the conversation over.
                    chat.Partner = chat.Partner.Length > 0 ? chat.Partner : raised.FromName;
                }
            }

            if (
                !mine
                && Context.Player.Name.Length > 0
                && message.Contains(Context.Player.Name, StringComparison.OrdinalIgnoreCase)
            )
            {
                Context
                    .State<ChatLog>()
                    .Announce(Context.Texts.Format("ui.chat.named", "{0} mentioned you", raised.FromName));
            }
        }

        // What a boss shouts or refuses is a warning, so it is not left to scroll away with the hits.
        if (IsBoss(raised.Subject))
        {
            Context.State<ChatLog>().Announce(message);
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
        if (
            Context.Self?.Profile is not { } profile
            || !Context.Content.Definitions.Classes.TryGet(profile.Class, out var characterClass)
        )
        {
            return defeated;
        }

        var map = Context.Content.Maps.TryGet(Context.World.CurrentMap, out var found) ? found.Definition : null;
        var percent = DeathPenalty.Percent(
            Context.Content.Rules.Death,
            map,
            Context.Self.Progression?.Level ?? Context.Player.Level
        );
        var cost =
            percent > 0
                ? Context.Texts.Format("ui.death.cost", "You lose {0}% of this level's experience.", percent)
                : Context.Texts.Local("ui.death.free", "You lose no experience here.");
        var place = DeathPenalty.ReturnPlace(map, characterClass);
        return Context.Content.Maps.TryGet(place.Map, out var back)
            ? Context.Texts.Format(
                "ui.death.return",
                "{0}\n{1}\nYou wake up in {2}.",
                defeated,
                cost,
                Context.Texts.Text(back.Definition.Name)
            )
            : defeated + "\n" + cost;
    }

    /// <summary>
    /// The localized name of the map the local player stands on, with the time of day when the game has a
    /// clock; empty before placement.
    /// </summary>
    public string MapName() =>
        !Context.World.CurrentMap.IsEmpty && Context.Content.Maps.TryGet(Context.World.CurrentMap, out var map)
            ? _minute is { } minute
                ? string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{Context.Texts.Text(map.Definition.Name)}  {minute / 60:00}:{minute % 60:00}"
                )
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
            var night = Context.Content.Rules.Clock.IsNight(now);
            if (night != Context.Content.Rules.Clock.IsNight(before))
            {
                Context
                    .State<ChatLog>()
                    .Add(
                        night
                            ? Context.Texts.Local("ui.clock.night", "Night falls.")
                            : Context.Texts.Local("ui.clock.day", "Day breaks.")
                    );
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
        var danger =
            SafePlaces.AllowsFighting(definition, Context.Content.Rules.FairPlay)
            && !SafePlaces.Contains(definition, self.Position.World);

        if (danger == _inDanger)
        {
            return;
        }

        _inDanger = danger;
        var text = danger
            ? Context.Texts.Local("ui.fight.danger", "Danger: players can attack you here")
            : Context.Texts.Local("ui.fight.safe", "Safe area");
        Context.State<ChatLog>().Add(text);
        Context.State<ChatLog>().Announce(text);
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["player.title"] = () =>
            Context.Texts.Format(
                "ui.hud.player_title",
                "{0}   level {1}",
                Context.Player.Name,
                Context.Self?.Progression?.Level ?? Context.Player.Level
            );
        bindings.Values["player.health"] = () =>
            Context.Self is { } p
                ? Context.Texts.Format("ui.hud.health", "Health {0}/{1}", p.Vitals.Hp, p.Vitals.MaxHp)
                : Context.Texts.Local("ui.hud.health_label", "Health");
        bindings.Values["player.mana"] = () =>
            Context.Self is { } p
                ? Context.Texts.Format("ui.hud.mana", "Mana {0}/{1}", p.Vitals.Mp, p.Vitals.MaxMp)
                : Context.Texts.Local("ui.hud.mana_label", "Mana");
        bindings.Percents["player.health_percent"] = () =>
            Context.Self is { } p ? Percent(p.Vitals.Hp, p.Vitals.MaxHp) : 0;
        bindings.Percents["player.mana_percent"] = () =>
            Context.Self is { } p ? Percent(p.Vitals.Mp, p.Vitals.MaxMp) : 0;
        bindings.Values["chat.log"] = () => Context.State<ChatLog>().Text();
        bindings.Lists["chat.tabs"] = TabRows;
        bindings.Lists["chat.links"] = LinkRows;

        bindings.Values["map.name"] = MapName;
        bindings.Values["game.hint"] = () => string.Empty;
        bindings.Values["game.notice"] = () => Context.State<ChatLog>().Notice;
        bindings.Values["hud.chat_placeholder"] = () =>
            Context.Texts.Local("ui.hud.chat_placeholder", "Press Enter to chat");
        bindings.Values["hud.help"] = () =>
            Context.Texts.Local("ui.hud.help", "WASD move · Shift run · Space attack · F take · E talk");
        bindings.Lists["player.vitals"] = VitalRows;
        bindings.Flags["player.in_combat"] = () => Combat.InCombat;
        bindings.Values["player.combat_seconds"] = () =>
            Combat.SecondsLeft is > 0 and var left
                ? Context.Texts.Format("ui.fight.in_combat", "In combat ({0}s)", left)
            : _inDanger ? Context.Texts.Local("ui.fight.danger_zone", "Danger zone")
            : string.Empty;
    }

    private IReadOnlyList<ListEntry> TabRows() =>
        [
            .. Enum.GetValues<ChatTab>()
                .Select(tab => new ListEntry(
                    // The mark is a sign, not a colour.
                    (
                        Context.State<ChatLog>().Tab == tab ? ">"
                        : Context.State<ChatLog>().IsUnread(tab) ? "*"
                        : string.Empty
                    ) + Context.Texts.Local("ui.chat.tab." + tab.ToString().ToLowerInvariant(), tab.ToString()),
                    () => Context.State<ChatLog>().Tab = tab
                )),
        ];

    private List<ListEntry> LinkRows()
    {
        var rows = new List<ListEntry>();
        foreach (var id in Context.State<ChatLog>().Linked().Take(3))
        {
            if (Context.Content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(id), out var item))
            {
                rows.Add(
                    new ListEntry(
                        Context.Texts.Text(item.Name),
                        static () => { },
                        Hint: ItemText.Describe(Context, item, string.Empty).TrimEnd()
                    )
                );
            }
        }

        return rows;
    }

    private static double Percent(long value, long maximum) =>
        maximum <= 0 ? 0 : Math.Clamp(100.0 * value / maximum, 0, 100);

    /// <inheritdoc />
    public override Func<string>? DynamicValue(string name) =>
        TryParseVitalName(name, "value", out var key) ? () => VitalText(key) : null;

    /// <inheritdoc />
    public override Func<double>? DynamicPercent(string name) =>
        TryParseVitalName(name, "percent", out var key) ? () => VitalPercent(key) : null;

    /// <inheritdoc />
    public override Func<bool>? DynamicFlag(string name) =>
        TryParseVitalName(name, "visible", out var key) ? () => TryVital(key, out _, out _) : null;

    private List<ListEntry> VitalRows()
    {
        var all = Context.Content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        var rows = new List<ListEntry>(count);
        for (var index = 0; index < count; index++)
        {
            var key = all[index].Key;
            rows.Add(
                new ListEntry(VitalText(key), static () => { }, Bar: new ListBar(VitalPercent(key), all[index].Color))
            );
        }

        return rows;
    }

    private string VitalText(string key)
    {
        if (!TryVital(key, out var definition, out var index) || definition is null)
        {
            return string.Empty;
        }

        var current = Context.Self?.CustomVitals.Current(index) ?? 0;
        var maximum = Context.Self?.CustomVitals.Maximum(index) ?? definition.Maximum;
        return Context.Texts.Format(
            "ui.hud.vital",
            "{0} {1}/{2}",
            Context.Texts.Text(definition.Name),
            current,
            maximum
        );
    }

    private double VitalPercent(string key)
    {
        if (
            !TryVital(key, out var definition, out var index)
            || definition is null
            || Context.Self?.CustomVitals is not { } pools
        )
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
        if (name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith("." + suffix, StringComparison.Ordinal))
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
