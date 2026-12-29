using System.Collections.Immutable;
using CryBits.Client.Chat;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Quests;

namespace CryBits.Client.Quests;

/// <summary>The quest tracker and the quest log window.</summary>
public sealed class QuestsWindow(ScreenContext context) : ClientWindow(context)
{
    private ImmutableArray<QuestEntry>? _lastQuestLog;

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Quests;

    /// <summary>The local player's replicated quest log, or <see langword="null"/> before placement.</summary>
    public ImmutableArray<QuestEntry>? QuestLog => Context.Self?.QuestLog;

    /// <summary>
    /// The mark above an NPC: "?" when a quest can be handed in to them, "!" when they have one to offer, and
    /// empty otherwise. An offer behind other conditions is not marked: the player's program cannot judge them.
    /// </summary>
    /// <param name="npc">The kind of NPC.</param>
    /// <returns>The mark.</returns>
    public string MarkFor(ContentId<NpcDefinition> npc)
    {
        var definitions = Context.Content.Definitions;
        if (
            !definitions.Npcs.TryGet(npc, out var speaker)
            || speaker.Conversation is not { } conversation
            || !definitions.Get<DialogueDefinition>().TryGet(conversation, out var dialogue)
        )
        {
            return string.Empty;
        }

        var offered = false;
        foreach (var node in dialogue.Nodes)
        {
            foreach (var choice in node.Choices)
            {
                if (choice.FinishesQuest is { } finished && StateOf(finished) == QuestState.Ready)
                {
                    return "?";
                }

                offered |=
                    choice.StartsQuest is { } started
                    && node.Conditions.IsEmpty
                    && choice.Conditions.IsEmpty
                    && StateOf(started) == QuestState.Available
                    && definitions.Get<QuestDefinition>().TryGet(started, out var quest)
                    && quest.StartConditions.IsEmpty
                    && Meets(node.When)
                    && Meets(choice.When);
            }
        }

        return offered ? "!" : string.Empty;
    }

    private bool Meets(in DialogueCondition when) =>
        Context.Player.Level >= when.MinLevel && (when.Quest is not { } quest || StateOf(quest) == when.Is);

    // What the server would answer, as far as the replicated log and level tell.
    private QuestState StateOf(ContentId<QuestDefinition> id)
    {
        if (Entry(id) is { } entry)
        {
            return entry.Done ? QuestState.Done
                : IsReady(entry) ? QuestState.Ready
                : QuestState.Active;
        }

        return
            Context.Content.Definitions.Get<QuestDefinition>().TryGet(id, out var quest)
            && Context.Player.Level >= quest.MinLevel
            && (quest.Requires is not { } before || Entry(before) is { Done: true })
            ? QuestState.Available
            : QuestState.Locked;
    }

    private QuestEntry? Entry(ContentId<QuestDefinition> id)
    {
        if (Context.Self?.QuestLog is { } log)
        {
            foreach (var entry in log)
            {
                if (entry.Quest == id)
                {
                    return entry;
                }
            }
        }

        return null;
    }

    /// <summary>The accepted quests with their localized progress, in slot order.</summary>
    /// <returns>The quest lines.</returns>
    public IReadOnlyList<QuestLine> Quests()
    {
        var lines = new List<QuestLine>();
        if (Context.Self?.QuestLog is not { } log)
        {
            return lines;
        }

        foreach (var entry in log)
        {
            if (!entry.Quest.IsEmpty)
            {
                lines.Add(BuildQuestLine(entry));
            }
        }

        return lines;
    }

    /// <summary>The accepted quests that are not handed in yet, in slot order.</summary>
    /// <returns>The active quest lines.</returns>
    public IReadOnlyList<QuestLine> ActiveQuests()
    {
        var lines = new List<QuestLine>();
        foreach (var quest in Quests())
        {
            if (!quest.Done)
            {
                lines.Add(quest);
            }
        }

        return lines;
    }

    /// <summary>The tracker text: each active quest with its objectives.</summary>
    /// <returns>The tracker text, or empty when no quest is active.</returns>
    public string QuestTrackerText()
    {
        var lines = new List<string>();
        foreach (var quest in ActiveQuests())
        {
            var status = quest.Ready
                ? Context.Texts.Local("ui.quest.status_ready_short", "ready to hand in")
                : Context.Texts.Local("ui.quest.status_active_short", "active");
            lines.Add(Context.Texts.Format("ui.quest.tracker_entry", "{0} ({1})", quest.Name, status));
            foreach (var objective in quest.Objectives)
            {
                lines.Add(
                    Context.Texts.Format(
                        "ui.quest.objective_line",
                        "  {0} {1}",
                        objective.Met ? "[x]" : "[ ]",
                        objective.Text
                    )
                );
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>The quest log text: every accepted quest with its objectives and rewards.</summary>
    /// <returns>The quest log text.</returns>
    public string QuestLogText()
    {
        var quests = Quests();
        if (quests.Count == 0)
        {
            return Context.Texts.Local("ui.quest.none", "No quests yet.");
        }

        var lines = new List<string>();
        foreach (var quest in quests)
        {
            var status =
                quest.Done ? Context.Texts.Local("ui.quest.status_done", "Done")
                : quest.Ready ? Context.Texts.Local("ui.quest.status_ready", "Ready to hand in")
                : Context.Texts.Local("ui.quest.status_active", "Active");
            lines.Add(Context.Texts.Format("ui.quest.log_entry", "[{0}] {1}", status, quest.Name));
            if (quest.Description.Length > 0)
            {
                lines.Add("  " + quest.Description);
            }

            foreach (var objective in quest.Objectives)
            {
                lines.Add(
                    Context.Texts.Format(
                        "ui.quest.objective_line",
                        "  {0} {1}",
                        objective.Met ? "[x]" : "[ ]",
                        objective.Text
                    )
                );
            }

            lines.Add(Context.Texts.Format("ui.quest.log_rewards", "  Rewards: {0}", quest.Rewards));
        }

        return string.Join('\n', lines);
    }

    private QuestLine BuildQuestLine(in QuestEntry entry)
    {
        var content = Context.Content;
        if (!content.Definitions.Get<QuestDefinition>().TryGet(entry.Quest, out var quest))
        {
            return new QuestLine(
                entry.Quest,
                Context.Texts.Local("ui.quest.unknown", "Unknown quest"),
                string.Empty,
                entry.Done,
                false,
                [],
                Context.Texts.Local("ui.quest.reward_none", "None")
            );
        }

        var objectives = new List<QuestObjectiveLine>(quest.Objectives.Length);
        var allMet = quest.Objectives.Length > 0;
        for (
            var index = 0;
            index < quest.Objectives.Length && index < Gameplay.Shared.Quests.QuestLog.MaxObjectives;
            index++
        )
        {
            var objective = quest.Objectives[index];
            int current;
            string target;
            if (objective.Kill is { } kill)
            {
                current = entry.Kills(index);
                target = content.Definitions.Npcs.TryGet(kill, out var npc)
                    ? Context.Texts.Text(npc.Name)
                    : Context.Texts.Local("ui.quest.unknown_npc", "Unknown NPC");
            }
            else if (objective.Item is { } item)
            {
                current = Carried(item);
                target = Context.Names.Item(item);
            }
            else if (objective.Talk is { } talk)
            {
                current = entry.Kills(index);
                target = Context.Texts.Format(
                    "ui.quest.objective_talk",
                    "Talk to {0}",
                    content.Definitions.Npcs.TryGet(talk, out var speaker)
                        ? Context.Texts.Text(speaker.Name)
                        : Context.Texts.Local("ui.quest.unknown_npc", "Unknown NPC")
                );
            }
            else
            {
                current = entry.Kills(index);
                target =
                    objective.Reach is { } place && content.Maps.TryGet(place, out var map)
                        ? Context.Texts.Format(
                            "ui.quest.objective_reach",
                            "Go to {0}",
                            Context.Texts.Text(map.Definition.Name)
                        )
                        : Context.Texts.Local("ui.quest.unknown_objective", "Unknown objective");
            }

            if (!objective.Label.IsEmpty)
            {
                target = Context.Texts.Text(objective.Label);
            }

            // Two objectives for one item need their sum, as the server counts them.
            var met = current >= Needed(quest, objective);
            allMet &= met;
            objectives.Add(
                new QuestObjectiveLine(
                    Context.Texts.Format(
                        "ui.quest.objective_progress",
                        "{0} {1}/{2}",
                        target,
                        current,
                        objective.Count
                    ),
                    current,
                    objective.Count,
                    met
                )
            );
        }

        return new QuestLine(
            entry.Quest,
            Context.Texts.Text(quest.Name),
            quest.Description is { } description ? Context.Texts.Text(description) : string.Empty,
            entry.Done,
            !entry.Done && allMet,
            objectives,
            BuildRewards(quest)
        );
    }

    private string BuildRewards(QuestDefinition quest)
    {
        var parts = new List<string>();
        if (quest.Experience > 0)
        {
            parts.Add(Context.Texts.Format("ui.quest.reward_experience", "{0} experience", quest.Experience));
        }

        foreach (var reward in quest.Rewards)
        {
            parts.Add(
                Context.Texts.Format("ui.quest.reward_item", "{0} x{1}", Context.Names.Item(reward.Item), reward.Amount)
            );
        }

        return parts.Count == 0 ? Context.Texts.Local("ui.quest.reward_none", "None") : string.Join(", ", parts);
    }

    private int Carried(ContentId<ItemDefinition> item)
    {
        var total = 0;
        if (Context.Self?.Inventory is { } inventory)
        {
            for (var index = 0; index < inventory.Slots.Length; index++)
            {
                var slot = inventory[index];
                if (!slot.IsEmpty && slot.Item == item)
                {
                    total += slot.Amount;
                }
            }
        }

        return total;
    }

    private bool HasActiveQuests()
    {
        if (Context.Self?.QuestLog is not { } log)
        {
            return false;
        }

        foreach (var entry in log)
        {
            if (!entry.Quest.IsEmpty && !entry.Done)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public override void Update()
    {
        var current = Context.Self?.QuestLog;
        if (current == _lastQuestLog)
        {
            return;
        }

        var previous = _lastQuestLog;
        _lastQuestLog = current;
        if (previous is not { } old || current is not { } now)
        {
            return;
        }

        var slots = Math.Min(old.Length, now.Length);
        for (var slot = 0; slot < slots; slot++)
        {
            var before = old[slot];
            var after = now[slot];
            if (before.Quest.IsEmpty && !after.Quest.IsEmpty)
            {
                Context
                    .State<ChatLog>()
                    .Add(Context.Texts.Format("ui.quest.accepted", "Quest accepted: {0}", QuestName(after.Quest)));
                continue;
            }

            if (!before.Quest.IsEmpty && after.Quest.IsEmpty)
            {
                Context
                    .State<ChatLog>()
                    .Add(Context.Texts.Format("ui.quest.removed", "Quest removed: {0}", QuestName(before.Quest)));
                continue;
            }

            if (before.Quest.IsEmpty || before.Quest != after.Quest)
            {
                continue;
            }

            if (!before.Done && after.Done)
            {
                Context
                    .State<ChatLog>()
                    .Add(Context.Texts.Format("ui.quest.complete", "Quest complete: {0}", QuestName(after.Quest)));
                Context
                    .State<ChatLog>()
                    .Announce(Context.Texts.Format("ui.quest.complete", "Quest complete: {0}", QuestName(after.Quest)));
            }
            else if (!before.Done && !after.Done && !IsReady(before) && IsReady(after))
            {
                Context
                    .State<ChatLog>()
                    .Add(Context.Texts.Format("ui.quest.ready", "Quest ready to hand in: {0}", QuestName(after.Quest)));
                Context
                    .State<ChatLog>()
                    .Announce(
                        Context.Texts.Format("ui.quest.ready_notice", "Quest ready: {0}", QuestName(after.Quest))
                    );
            }
        }
    }

    // Objectives that ask for the same item need their sum, as the server counts them.
    private static long Needed(QuestDefinition quest, in QuestObjective objective)
    {
        if (objective.Item is not { } item)
        {
            return objective.Count;
        }

        return quest.Objectives.Where(o => o.Item == item).Sum(o => (long)o.Count);
    }

    private bool IsReady(in QuestEntry entry)
    {
        if (
            entry.Done
            || !Context.Content.Definitions.Get<QuestDefinition>().TryGet(entry.Quest, out var quest)
            || quest.Objectives.Length == 0
        )
        {
            return false;
        }

        for (
            var index = 0;
            index < quest.Objectives.Length && index < Gameplay.Shared.Quests.QuestLog.MaxObjectives;
            index++
        )
        {
            var objective = quest.Objectives[index];
            var have = objective.Item is { } item ? Carried(item) : entry.Kills(index);
            if (have < Needed(quest, objective))
            {
                return false;
            }
        }

        return true;
    }

    private string QuestName(ContentId<QuestDefinition> quest) =>
        Context.Content.Definitions.Get<QuestDefinition>().TryGet(quest, out var definition)
            ? Context.Texts.Text(definition.Name)
            : Context.Texts.Local("ui.quest.unknown", "Unknown quest");

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["hud.quest_log_title"] = () => Context.Texts.Local("ui.hud.quest_log_title", "Quest log");
        bindings.Flags["window.quest_log"] = () => IsOpen;
        bindings.Flags["quest.tracker.visible"] = HasActiveQuests;
        bindings.Values["quest.tracker"] = QuestTrackerText;
        bindings.Values["quest.log"] = QuestLogText;
        bindings.Values["quest.log.status"] = () => Context.Texts.Local("ui.quest.close_hint", "Press J to close.");
        bindings.Actions["rpg.toggle_quest_log"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_quest_log"] = () => IsOpen = false;
    }
}
