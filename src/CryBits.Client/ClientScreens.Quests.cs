using System.Globalization;
using CryBits.Client.Interface;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client;

/// <summary>One objective of an accepted quest with its current progress.</summary>
/// <param name="Text">The localized target and the current and needed counts.</param>
/// <param name="Current">The current count.</param>
/// <param name="Count">The count the objective needs.</param>
/// <param name="Met">Whether the objective is complete.</param>
public sealed record QuestObjectiveLine(string Text, int Current, int Count, bool Met);

/// <summary>One accepted quest with its localized text, objectives and rewards.</summary>
/// <param name="Quest">The quest definition identity.</param>
/// <param name="Name">The localized quest name.</param>
/// <param name="Description">The localized quest description, or empty.</param>
/// <param name="Done">Whether the quest was handed in.</param>
/// <param name="Ready">Whether every objective is met and the quest can be handed in.</param>
/// <param name="Objectives">The objective lines in definition order.</param>
/// <param name="Rewards">The localized reward summary.</param>
public sealed record QuestLine(
    ContentId<QuestDefinition> Quest,
    string Name,
    string Description,
    bool Done,
    bool Ready,
    IReadOnlyList<QuestObjectiveLine> Objectives,
    string Rewards);

/// <summary>The quest tracker and the quest log window.</summary>
public sealed partial class ClientScreens
{
    private QuestLogView? _lastQuestLog;

    /// <summary>Whether the quest log window is open.</summary>
    public bool QuestLogOpen { get; set; }

    /// <summary>The local player's replicated quest log, or <see langword="null"/> before placement.</summary>
    public QuestLogView? QuestLog => Player?.QuestLog;

    /// <summary>The accepted quests with their localized progress, in slot order.</summary>
    /// <returns>The quest lines.</returns>
    public IReadOnlyList<QuestLine> Quests()
    {
        var lines = new List<QuestLine>();
        if (Player?.QuestLog is not { } log)
        {
            return lines;
        }

        foreach (QuestEntryView entry in log.Entries)
        {
            if (!entry.IsEmpty)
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
        foreach (QuestLine quest in Quests())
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
        foreach (QuestLine quest in ActiveQuests())
        {
            string status = quest.Ready ? "ready to hand in" : "active";
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{quest.Name} ({status})"));
            foreach (QuestObjectiveLine objective in quest.Objectives)
            {
                lines.Add($"  {(objective.Met ? "[x]" : "[ ]")} {objective.Text}");
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>The quest log text: every accepted quest with its objectives and rewards.</summary>
    /// <returns>The quest log text.</returns>
    public string QuestLogText()
    {
        IReadOnlyList<QuestLine> quests = Quests();
        if (quests.Count == 0)
        {
            return "No quests yet.";
        }

        var lines = new List<string>();
        foreach (QuestLine quest in quests)
        {
            string status = quest.Done ? "Done" : quest.Ready ? "Ready to hand in" : "Active";
            lines.Add($"[{status}] {quest.Name}");
            if (quest.Description.Length > 0)
            {
                lines.Add("  " + quest.Description);
            }

            foreach (QuestObjectiveLine objective in quest.Objectives)
            {
                lines.Add($"  {(objective.Met ? "[x]" : "[ ]")} {objective.Text}");
            }

            lines.Add($"  Rewards: {quest.Rewards}");
        }

        return string.Join('\n', lines);
    }

    private QuestLine BuildQuestLine(in QuestEntryView entry)
    {
        ContentSnapshot content = Content;
        if (!content.Definitions.Get<QuestDefinition>().TryGet(entry.Quest, out QuestDefinition? quest))
        {
            return new QuestLine(entry.Quest, "Unknown quest", string.Empty, entry.Done, false, [], "None");
        }

        var objectives = new List<QuestObjectiveLine>(quest.Objectives.Length);
        var allMet = quest.Objectives.Length > 0;
        for (var index = 0; index < quest.Objectives.Length && index < QuestEntryView.MaxObjectives; index++)
        {
            QuestObjective objective = quest.Objectives[index];
            int current;
            string target;
            if (objective.Kill is { } kill)
            {
                current = entry.Kills(index);
                target = content.Definitions.Npcs.TryGet(kill, out NpcDefinition? npc)
                    ? Text(npc.Name)
                    : "Unknown NPC";
            }
            else if (objective.Item is { } item)
            {
                current = Carried(item);
                target = ItemName(item);
            }
            else
            {
                current = 0;
                target = "Unknown objective";
            }

            bool met = current >= objective.Count;
            allMet &= met;
            objectives.Add(new QuestObjectiveLine(
                string.Create(CultureInfo.InvariantCulture, $"{target} {current}/{objective.Count}"),
                current,
                objective.Count,
                met));
        }

        return new QuestLine(
            entry.Quest,
            Text(quest.Name),
            quest.Description is { } description ? Text(description) : string.Empty,
            entry.Done,
            !entry.Done && allMet,
            objectives,
            BuildRewards(quest));
    }

    private string BuildRewards(QuestDefinition quest)
    {
        var parts = new List<string>();
        if (quest.Experience > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{quest.Experience} experience"));
        }

        foreach (ItemStackDefinition reward in quest.Rewards)
        {
            parts.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{ItemName(reward.Item)} x{reward.Amount}"));
        }

        return parts.Count == 0 ? "None" : string.Join(", ", parts);
    }

    private int Carried(ContentId<ItemDefinition> item)
    {
        var total = 0;
        if (Player?.Inventory is { } inventory)
        {
            for (var index = 0; index < inventory.Slots.Length; index++)
            {
                InventorySlotView slot = inventory[index];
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
        if (Player?.QuestLog is not { } log)
        {
            return false;
        }

        foreach (QuestEntryView entry in log.Entries)
        {
            if (!entry.IsEmpty && !entry.Done)
            {
                return true;
            }
        }

        return false;
    }

    private void UpdateQuestChanges()
    {
        QuestLogView? current = Player?.QuestLog;
        if (ReferenceEquals(current, _lastQuestLog))
        {
            return;
        }

        QuestLogView? previous = _lastQuestLog;
        _lastQuestLog = current;
        if (previous is null || current is null)
        {
            return;
        }

        int slots = Math.Min(previous.Entries.Length, current.Entries.Length);
        for (var slot = 0; slot < slots; slot++)
        {
            QuestEntryView before = previous[slot];
            QuestEntryView after = current[slot];
            if (before.IsEmpty && !after.IsEmpty)
            {
                Log($"Quest accepted: {QuestName(after.Quest)}");
                continue;
            }

            if (!before.IsEmpty && after.IsEmpty)
            {
                Log($"Quest removed: {QuestName(before.Quest)}");
                continue;
            }

            if (before.IsEmpty || before.Quest != after.Quest)
            {
                continue;
            }

            if (!before.Done && after.Done)
            {
                Log($"Quest complete: {QuestName(after.Quest)}");
                Announce($"Quest complete: {QuestName(after.Quest)}");
            }
            else if (!before.Done && !after.Done && !IsReady(before) && IsReady(after))
            {
                Log($"Quest ready to hand in: {QuestName(after.Quest)}");
                Announce($"Quest ready: {QuestName(after.Quest)}");
            }
        }
    }

    private bool IsReady(in QuestEntryView entry)
    {
        if (entry.Done
            || !Content.Definitions.Get<QuestDefinition>().TryGet(entry.Quest, out QuestDefinition? quest)
            || quest.Objectives.Length == 0)
        {
            return false;
        }

        for (var index = 0; index < quest.Objectives.Length && index < QuestEntryView.MaxObjectives; index++)
        {
            QuestObjective objective = quest.Objectives[index];
            int have = objective.Item is { } item ? Carried(item) : entry.Kills(index);
            if (have < objective.Count)
            {
                return false;
            }
        }

        return true;
    }

    private string QuestName(ContentId<QuestDefinition> quest) =>
        Content.Definitions.Get<QuestDefinition>().TryGet(quest, out QuestDefinition? definition)
            ? Text(definition.Name)
            : "Unknown quest";

    private void BindQuests(InterfaceBindings b)
    {
        b.Flags["window.quest_log"] = () => QuestLogOpen;
        b.Flags["quest.tracker.visible"] = HasActiveQuests;
        b.Values["quest.tracker"] = QuestTrackerText;
        b.Values["quest.log"] = QuestLogText;
        b.Values["quest.log.status"] = () => "Press J to close.";
        b.Actions["rpg.toggle_quest_log"] = () => QuestLogOpen = !QuestLogOpen;
        b.Actions["rpg.close_quest_log"] = () => QuestLogOpen = false;
    }
}
