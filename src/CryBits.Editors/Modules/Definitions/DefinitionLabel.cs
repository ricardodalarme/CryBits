using CryBits.Content.Localization;

namespace CryBits.Editors.Modules.Definitions;

/// <summary>What a list or picker calls a definition.</summary>
public static class DefinitionLabel
{
    /// <summary>The translated name, else the name key, else the identity.</summary>
    public static string For(Guid id, LocalizationKey name, LocalizationSet? text) =>
        name.IsEmpty ? id.ToString("D")
        : text is not null && text.TryGet(name, out var value) && value.Length > 0 ? value
        : name.Value;
}
