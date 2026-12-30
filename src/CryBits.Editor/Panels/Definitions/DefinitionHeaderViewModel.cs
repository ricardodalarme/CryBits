using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The head of the form: picture, name, kind and key.</summary>
public sealed class DefinitionHeaderViewModel : ViewModelBase
{
    /// <summary>The definition's name.</summary>
    public string Title
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>The kind and the key, such as <c>Item · ember_tonic</c>.</summary>
    public string Caption
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>The definition's picture file.</summary>
    public string? ImagePath
    {
        get;
        private set => SetProperty(ref field, value);
    }

    internal void Show(
        ContentType kind,
        object? definition,
        string? label,
        Func<AssetId, string?>? picture,
        ContentSnapshot? content = null
    )
    {
        Title = label ?? $"New {kind.Title.ToLowerInvariant()}";
        var key = definition?.GetType().GetProperty("Key")?.GetValue(definition) as string;
        key ??= label is null ? null : Slug(label);
        Caption = key is null ? kind.Title : $"{kind.Title} · {key}";
        // A summon has no picture of its own: it looks like the NPC it calls.
        var shown = definition is SummonDefinition summon
            ? content?.Definitions.Get<NpcDefinition>().Items.FirstOrDefault(npc => npc.Id == summon.Npc)
            : definition;
        var property = shown?.GetType().GetProperty("Icon") ?? shown?.GetType().GetProperty("Sprite");
        ImagePath = property?.GetValue(shown) is AssetId asset ? picture?.Invoke(asset) : null;
    }

    private static string Slug(string label) =>
        string.Join(
            '_',
            new string([.. label.ToLowerInvariant().Select(static c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries
            )
        );
}
