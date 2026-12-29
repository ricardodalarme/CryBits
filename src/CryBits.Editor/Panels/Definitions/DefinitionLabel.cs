using CryBits.Content.Localization;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>What a list or picker calls a definition.</summary>
public static class DefinitionLabel
{
    /// <summary>The translated name, else the name key, else the identity.</summary>
    public static string For(Guid id, LocalizationKey name, LocalizationSet? text) =>
        name.IsEmpty ? id.ToString("D")
        : text is not null && text.TryGet(name, out var value) && value.Length > 0 ? value
        : name.Value;
}

/// <summary>What a list or picker calls a dialogue, which has no name key.</summary>
public static class DialogueLabel
{
    /// <summary>The first node's translated line, else the identity.</summary>
    public static string For(Content.Definitions.Dialogues.DialogueDefinition dialogue, LocalizationSet? text)
    {
        foreach (var node in dialogue.Nodes)
        {
            if (!node.Text.IsEmpty)
            {
                return ForKey(node.Text, text);
            }
        }

        return FormattableString.Invariant($"Dialogue {dialogue.Id.Value:N}");
    }

    private static string ForKey(LocalizationKey key, LocalizationSet? text) =>
        text is not null && text.TryGet(key, out var value) && value.Length > 0 ? value : key.Value;
}
