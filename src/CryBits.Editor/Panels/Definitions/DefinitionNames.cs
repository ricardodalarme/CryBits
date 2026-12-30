using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Pipeline;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>What the author calls any definition or map of a snapshot.</summary>
public static class DefinitionNames
{
    /// <summary>The name of one definition, or <see langword="null"/> when the snapshot lacks it.</summary>
    public static string? Find(ContentSnapshot content, ContentType type, Guid id)
    {
        var definition = type.Items(content.Definitions).FirstOrDefault(candidate => type.IdOf(candidate) == id);
        return definition switch
        {
            null => null,
            DialogueDefinition dialogue => DialogueLabel.For(dialogue, content.Localization),
            _ => DefinitionLabel.For(id, DefinitionForm.ReadName(definition), content.Localization),
        };
    }

    /// <summary>The definitions and maps that name a definition, as a dialog lists them.</summary>
    public static IReadOnlyList<DialogRow> UsesOf(ContentSnapshot content, ContentType type, Guid id) =>
        [
            .. ContentReferences
                .UsesOfDefinition(content, type.RecordType, id)
                .Where(usage => Guid.Parse(usage.Id) != id)
                .Select(usage =>
                {
                    var user = Guid.Parse(usage.Id);
                    var userType = ContentType.Find(usage.Kind);
                    var name = userType is null ? FindMap(content, user) : Find(content, userType, user);
                    return new DialogRow(name ?? usage.Source, usage.Kind);
                }),
        ];

    /// <summary>The definitions and maps that lead to a map, as a dialog lists them.</summary>
    public static IReadOnlyList<DialogRow> UsesOfMap(ContentSnapshot content, MapId map) =>
        [
            .. ContentReferences
                .UsesOfMap(content, map)
                .GroupBy(usage => (usage.Kind, Id: Guid.Parse(usage.Id)))
                .Select(group =>
                {
                    var type = ContentType.Find(group.Key.Kind);
                    var name = type is null ? FindMap(content, group.Key.Id) : Find(content, type, group.Key.Id);
                    var times = group.Count() > 1 ? FormattableString.Invariant($", {group.Count()} places") : "";
                    return new DialogRow(name ?? group.First().Source, group.Key.Kind + times);
                }),
        ];

    /// <summary>Every definition of one kind as a picker offers it, by name.</summary>
    public static IReadOnlyList<PickerItem> PickerItems(ContentSnapshot content, ContentType type) =>
        [
            .. type.Items(content.Definitions)
                .Select(type.IdOf)
                .Select(id => new PickerItem(id.ToString("D"), Find(content, type, id) ?? id.ToString("D"), type.Title))
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase),
        ];

    /// <summary>The name of one map, or <see langword="null"/> when the snapshot lacks it.</summary>
    public static string? FindMap(ContentSnapshot content, Guid id) =>
        content.Maps.Items.FirstOrDefault(map => map.Definition.Id.Value == id) is { } map
            ? DefinitionLabel.For(id, map.Definition.Name, content.Localization)
            : null;
}
