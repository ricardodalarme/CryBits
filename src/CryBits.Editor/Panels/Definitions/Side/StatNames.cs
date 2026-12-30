using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Stats;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>What the author calls a stat.</summary>
internal static class StatNames
{
    public static string Of(ContentSnapshot content, string key)
    {
        var custom = content.Definitions.Stats.Items.FirstOrDefault(stat => stat.Key == key);
        var name = custom?.Name ?? (BuiltInStats.IsBuiltIn(key) ? BuiltInStats.NameKey(key) : default);
        return !name.IsEmpty && content.Localization.Get(name) is { Length: > 0 } text && text != name.Value
            ? text
            : DefinitionFormSchema.Humanize(key.Replace('_', ' '));
    }
}
