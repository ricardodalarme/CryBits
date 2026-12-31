using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The nodes a choice may lead to, kept the same in every picker.</summary>
internal static class DialogueNextChoices
{
    internal static ReferenceChoice For(string? next) =>
        string.IsNullOrEmpty(next) ? new ReferenceChoice(null, "End conversation") : new ReferenceChoice(next, next);

    internal static void Refresh(IReadOnlyList<DialogueNodeRow> nodes)
    {
        var keys = nodes
            .Select(static node => node.Key?.Trim() ?? string.Empty)
            .Where(static key => key.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var choices = new List<ReferenceChoice> { new(null, "End conversation") };
        choices.AddRange(keys.Select(static key => new ReferenceChoice(key, key)));
        var known = choices.Select(static choice => choice.Id ?? string.Empty).ToHashSet(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            var missing = node
                .Choices.Select(static choice => choice.Next.Id)
                .Where(id => !string.IsNullOrEmpty(id) && !known.Contains(id!))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            foreach (var key in missing)
            {
                choices.Add(new ReferenceChoice(key, FormattableString.Invariant($"Missing node '{key}'")));
                known.Add(key!);
            }
        }

        var options = choices.AsReadOnly();
        foreach (var node in nodes)
        {
            node.SetNextOptions(options);
            foreach (var choice in node.Choices)
            {
                choice.SetNextOptions(options);
                if (choice.Next is { IsNone: false } current)
                {
                    var match = options.FirstOrDefault(option =>
                        string.Equals(option.Id, current.Id, StringComparison.Ordinal)
                    );
                    if (match is not null && !ReferenceEquals(match, choice.Next) && match != choice.Next)
                    {
                        choice.Next = match;
                    }
                }
            }
        }
    }
}
