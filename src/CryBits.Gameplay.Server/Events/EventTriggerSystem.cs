using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// Notices what happened to each player that an event waits for and puts it on the player's list, which the
/// <see cref="EventSystem"/> works through.
/// </summary>
/// <remarks>
/// What was last seen is saved with the character, next to the list, so each change counts once. What a
/// character already is when an event is first added counts as no change.
/// </remarks>
[System(
    Name = "rpg.event_triggers",
    Phase = SystemPhase.GlobalDomain,
    Reads = [
        typeof(EventViews),
        typeof(VitalPools),
        typeof(ProgressionState),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(QuestLog),
        typeof(NpcState),
        typeof(SummonState),
    ],
    RunsAfter = ["rpg.quests", "rpg.trade"],
    Cadence = 1
)]
public sealed class EventTriggerSystem : ISystem
{
    // A jump of many levels at once asks for no more than this many runs.
    private const int MaxLevelsAtOnce = 8;

    private const string LevelKey = "rpg.t.level";
    private const string DeadKey = "rpg.t.dead";
    private const string WornKey = "rpg.t.worn";
    private const string HasKey = "rpg.t.has";
    private const string DoneKey = "rpg.t.done";

    private readonly VariableStore _variables;
    private readonly Dictionary<EntityKey, Cache> _players = [];
    private readonly HashSet<EventTrigger> _watched = [];
    private readonly List<(string Key, string Marker, VariableScope Scope)> _watchedVariables = [];
    private ContentSnapshot? _content;

    /// <summary>Initializes the system.</summary>
    /// <param name="variables">Where what was last seen and the waiting events are kept.</param>
    public EventTriggerSystem(VariableStore? variables = null)
    {
        _variables = variables ?? new VariableStore();
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (!ReferenceEquals(_content, context.Content))
        {
            Watch(context.Content);
        }

        if (_watched.Count == 0)
        {
            return;
        }

        var world = context.World;
        var tick = context.Tick.Tick.Value;
        if (_watched.Contains(EventTrigger.Kill) && context.Events is { } events)
        {
            foreach (var death in events.Read<EntityDiedEvent>())
            {
                if (
                    death.Killer is { } killer
                    && killer != death.Entity
                    && world.Entities.IsAlive(killer)
                    && !(world.Components.TryGet<SummonState>(out _) && world.Has<SummonState>(death.Entity))
                    && world.Has<EventViews>(killer)
                )
                {
                    var about =
                        world.Entities.IsAlive(death.Entity) && world.Has<NpcState>(death.Entity)
                            ? world.Read<NpcState>(death.Entity).Definition.Value.ToString("D")
                            : string.Empty;
                    Happened(context, world.Entities.Key(killer), EventTrigger.Kill, about);
                }
            }
        }

        foreach (var actor in world.Query<EventViews>())
        {
            var key = world.Entities.Key(actor);
            if (!_players.TryGetValue(key, out var cache))
            {
                _players[key] = cache = new Cache();
            }

            cache.Seen = tick;
            Level(context, actor, key);
            Death(context, actor, key);
            Items(context, actor, key, cache);
            Quests(context, actor, key, cache);
            Variables(context, key);
        }

        // A player who left is compared with what was saved when they are back.
        foreach (var (key, cache) in _players)
        {
            if (cache.Seen != tick)
            {
                _players.Remove(key);
            }
        }
    }

    private void Watch(ContentSnapshot content)
    {
        _content = content;
        _players.Clear();
        _watched.Clear();
        _watchedVariables.Clear();
        foreach (var definition in content.Definitions.Events.All)
        {
            foreach (var page in definition.Pages)
            {
                if (!page.Trigger.IsPlaceless())
                {
                    continue;
                }

                _watched.Add(page.Trigger);
                if (
                    page.Trigger == EventTrigger.VariableChanged
                    && !_watchedVariables.Exists(one => one.Key == page.About)
                )
                {
                    var scope = VariableScope.Character;
                    foreach (var declared in content.Definitions.Variables.All)
                    {
                        if (declared.Key == page.About)
                        {
                            scope = declared.Scope;
                        }
                    }

                    _watchedVariables.Add((page.About, Marker("rpg.t.var.", page.About), scope));
                }
            }
        }
    }

    // A key can be as long as a variable name allows, so the name of what was last seen is made from it.
    private static string Marker(string prefix, string key)
    {
        var hash = 14695981039346656037UL;
        foreach (var character in key)
        {
            hash = (hash ^ character) * 1099511628211UL;
        }

        return prefix + hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private void Happened(in SystemContext context, EntityKey key, EventTrigger trigger, string about) =>
        EventTriggers.Happened(_variables, context.Content, key, trigger, about);

    private bool Known(EntityKey key, string variable) =>
        _variables.TryGet(VariableScope.Character, key.Value, variable, out _);

    private void Level(in SystemContext context, EntityHandle actor, EntityKey key)
    {
        if (!_watched.Contains(EventTrigger.LevelUp) || !context.World.Has<ProgressionState>(actor))
        {
            return;
        }

        var level = context.World.Read<ProgressionState>(actor).Level;
        var before = _variables.GetCharacterNumber(key, LevelKey);
        if (before == level)
        {
            return;
        }

        _variables.SetNumber(VariableScope.Character, key.Value, LevelKey, level);
        for (var gained = 0; before > 0 && gained < Math.Min(level - before, MaxLevelsAtOnce); gained++)
        {
            Happened(context, key, EventTrigger.LevelUp, string.Empty);
        }
    }

    private void Death(in SystemContext context, EntityHandle actor, EntityKey key)
    {
        if (
            (!_watched.Contains(EventTrigger.Death) && !_watched.Contains(EventTrigger.Respawn))
            || !context.World.Has<VitalPools>(actor)
        )
        {
            return;
        }

        var dead = context.World.Read<VitalPools>(actor).IsDead;
        if (dead != _variables.GetSwitch(VariableScope.Character, key.Value, DeadKey))
        {
            _variables.SetSwitch(VariableScope.Character, key.Value, DeadKey, dead);
            Happened(context, key, dead ? EventTrigger.Death : EventTrigger.Respawn, string.Empty);
        }
    }

    // What is worn and what is carried are looked at together, so taking a thing off is not gaining it.
    private void Items(in SystemContext context, EntityHandle actor, EntityKey key, Cache cache)
    {
        var worn = _watched.Contains(EventTrigger.Equipment);
        var gained = _watched.Contains(EventTrigger.ItemGained);
        var world = context.World;
        if (!world.Has<InventoryState>(actor) || !world.Has<EquipmentState>(actor))
        {
            return;
        }

        var inventory = world.Read<InventoryState>(actor);
        var equipment = world.Read<EquipmentState>(actor);
        var first = !cache.HasItems;
        if (!first && inventory == cache.Inventory && equipment == cache.Equipment)
        {
            return;
        }

        cache.HasItems = true;
        cache.Inventory = inventory;
        cache.Equipment = equipment;

        // A change to the bag may make room for what an event could not give.
        EventTriggers.Retry(_variables, key);
        if (worn)
        {
            Worn(context, key, equipment);
        }

        if (gained)
        {
            Gained(context, key, cache, inventory, equipment);
        }
    }

    private void Worn(in SystemContext context, EntityKey key, in EquipmentState equipment)
    {
        var known = Known(key, WornKey);
        var changed = false;
        var putOn = 0;
        for (var slot = 0; slot < EquipmentState.Capacity; slot++)
        {
            var item = equipment.Get(slot);
            var now = item.IsEmpty ? string.Empty : item.Item.Value.ToString("D");
            var marker = string.Create(CultureInfo.InvariantCulture, $"{WornKey}.{slot}");
            if (now == _variables.GetText(VariableScope.Character, key.Value, marker))
            {
                continue;
            }

            _variables.SetText(VariableScope.Character, key.Value, marker, now);
            changed = true;
            if (known && now.Length > 0)
            {
                putOn++;
                Happened(context, key, EventTrigger.Equipment, now);
            }
        }

        _variables.SetSwitch(VariableScope.Character, key.Value, WornKey, true);
        if (known && changed && putOn == 0)
        {
            Happened(context, key, EventTrigger.Equipment, string.Empty);
        }
    }

    private void Gained(
        in SystemContext context,
        EntityKey key,
        Cache cache,
        in InventoryState inventory,
        in EquipmentState equipment
    )
    {
        var totals = new SortedDictionary<Guid, long>();
        foreach (var stack in inventory.Slots)
        {
            Count(totals, stack);
        }

        foreach (var stack in equipment.Slots)
        {
            Count(totals, stack);
        }

        // What was held a moment ago and is gone now is remembered as none.
        foreach (var item in cache.Items)
        {
            totals.TryAdd(item, 0);
        }

        var known = Known(key, HasKey);
        cache.Items.Clear();
        foreach (var (item, total) in totals)
        {
            var marker = string.Create(CultureInfo.InvariantCulture, $"{HasKey}.{item:N}");
            var before = _variables.GetCharacterNumber(key, marker);
            if (total > 0)
            {
                cache.Items.Add(item);
            }

            if (total == before)
            {
                continue;
            }

            _variables.SetNumber(VariableScope.Character, key.Value, marker, total);
            if (known && total > before)
            {
                Happened(context, key, EventTrigger.ItemGained, item.ToString("D"));
            }
        }

        _variables.SetSwitch(VariableScope.Character, key.Value, HasKey, true);

        static void Count(SortedDictionary<Guid, long> totals, ItemStack stack)
        {
            if (!stack.IsEmpty)
            {
                totals[stack.Item.Value] = totals.GetValueOrDefault(stack.Item.Value) + stack.Amount;
            }
        }
    }

    private void Quests(in SystemContext context, EntityHandle actor, EntityKey key, Cache cache)
    {
        if (!_watched.Contains(EventTrigger.QuestFinished) || !context.World.Has<QuestLog>(actor))
        {
            return;
        }

        var log = context.World.Read<QuestLog>(actor);
        if (cache.HasQuests && log == cache.Quests)
        {
            return;
        }

        cache.HasQuests = true;
        cache.Quests = log;
        var known = Known(key, DoneKey);
        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            var entry = log[slot];
            if (entry.Quest.IsEmpty)
            {
                continue;
            }

            var marker = string.Create(CultureInfo.InvariantCulture, $"{DoneKey}.{entry.Quest.Value:N}");
            if (entry.Done == _variables.GetSwitch(VariableScope.Character, key.Value, marker))
            {
                continue;
            }

            _variables.SetSwitch(VariableScope.Character, key.Value, marker, entry.Done);
            if (known && entry.Done)
            {
                Happened(context, key, EventTrigger.QuestFinished, entry.Quest.Value.ToString("D"));
            }
        }

        _variables.SetSwitch(VariableScope.Character, key.Value, DoneKey, true);
    }

    private void Variables(in SystemContext context, EntityKey key)
    {
        foreach (var (watched, marker, scope) in _watchedVariables)
        {
            var owner = scope == VariableScope.World ? Guid.Empty : key.Value;
            var now = _variables.TryGet(scope, owner, watched, out var value) ? value.ToDisplayString() : string.Empty;
            var known = _variables.TryGet(VariableScope.Character, key.Value, marker, out var before);
            if (known && before.TextValue == now)
            {
                continue;
            }

            _variables.SetText(VariableScope.Character, key.Value, marker, now);
            if (known)
            {
                Happened(context, key, EventTrigger.VariableChanged, watched);
            }
        }
    }

    // What was looked at last tick, so an unchanged bag or quest log costs a comparison.
    private sealed class Cache
    {
        public long Seen;
        public bool HasItems;
        public InventoryState Inventory;
        public EquipmentState Equipment;
        public readonly List<Guid> Items = [];
        public bool HasQuests;
        public QuestLog Quests;
    }
}
