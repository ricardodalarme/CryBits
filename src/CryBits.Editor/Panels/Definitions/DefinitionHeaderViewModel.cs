using Avalonia.Media;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The head of the form: picture or colour, name, kind and key.</summary>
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
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasImageOrSwatch));
            }
        }
    }

    /// <summary>The definition's colour, when it has one.</summary>
    public IBrush? Swatch
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasImageOrSwatch));
            }
        }
    }

    /// <summary>Whether the summary has an image or colour to show.</summary>
    public bool HasImageOrSwatch => ImagePath is not null || Swatch is not null;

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
        Swatch = definition switch
        {
            DamageTypeDefinition damageType => Brush(damageType.Color),
            VitalDefinition vital => Brush(vital.Color),
            StaffRoleDefinition role => Brush(role.Color),
            RarityDefinition rarity => Brush(rarity.Color),
            _ => null,
        };
        // A summon has no picture of its own: it looks like the NPC it calls.
        var shown = definition is SummonDefinition summon
            ? content?.Definitions.Get<NpcDefinition>().Items.FirstOrDefault(npc => npc.Id == summon.Npc)
            : definition;
        var property = shown?.GetType().GetProperty("Icon") ?? shown?.GetType().GetProperty("Sprite");
        ImagePath = property?.GetValue(shown) is AssetId asset ? picture?.Invoke(asset) : null;
    }

    private static SolidColorBrush Brush(LookTint tint) => new(Color.FromRgb(tint.R, tint.G, tint.B));

    private static string Slug(string label) =>
        string.Join(
            '_',
            new string([.. label.ToLowerInvariant().Select(static c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries
            )
        );
}
