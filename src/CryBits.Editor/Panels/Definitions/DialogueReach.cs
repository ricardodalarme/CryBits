
namespace CryBits.Editor.Panels.Definitions;

/// <summary>Which lines of a dialogue a conversation can ever say.</summary>
public static class DialogueReach
{
    /// <summary>
    /// The lines a conversation can start at: it takes the first whose conditions hold, so none after a
    /// line without conditions.
    /// </summary>
    public static IEnumerable<DialogueNodeRow> Starts(IReadOnlyList<DialogueNodeRow> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            if (!HasStartCondition(node))
            {
                yield break;
            }
        }
    }

    /// <summary>Whether the line is said only when something holds.</summary>
    public static bool HasStartCondition(DialogueNodeRow node) =>
        !node.ConditionQuest.IsNone || node.ConditionMinLevel > 0 || node.Conditions.Rows.Count > 0;

    /// <summary>The lines no start and no chain of choices leads to.</summary>
    public static IReadOnlySet<DialogueNodeRow> Unreachable(IReadOnlyList<DialogueNodeRow> nodes)
    {
        var byKey = new Dictionary<string, DialogueNodeRow>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            byKey.TryAdd(node.Key, node);
        }

        var rest = new HashSet<DialogueNodeRow>(nodes);
        var open = new Stack<DialogueNodeRow>(Starts(nodes));
        while (open.TryPop(out var node))
        {
            if (!rest.Remove(node))
            {
                continue;
            }

            foreach (var choice in node.Choices)
            {
                if (choice.Next.Id is { } key && byKey.TryGetValue(key, out var next))
                {
                    open.Push(next);
                }
            }
        }

        return rest;
    }
}
