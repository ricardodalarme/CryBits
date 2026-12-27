using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The attribute tool: the blocked marker, light and trigger it writes on a tile.</summary>
public sealed class MapAttributeTool : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly Func<TilePosition?> _selected;

    internal MapAttributeTool(MapDraft draft, Func<TilePosition?> selected)
    {
        _draft = draft;
        _selected = selected;
        ApplyCommand = new RelayCommand(() => Apply(), () => _draft.Map is not null);
    }

    /// <summary>The command that stages the inspector's attribute values on the selected tile.</summary>
    public RelayCommand ApplyCommand { get; }

    private bool _attributeBlocked;
    private bool _attributeBridge;
    private bool _attributeStairs;
    private int _attributeLight;
    private string _attributeTrigger = string.Empty;

    private static readonly LookTint?[] LightColors =
    [
        null, new LookTint(255, 244, 220), new LookTint(120, 170, 255), new LookTint(110, 220, 130),
        new LookTint(255, 90, 70), new LookTint(180, 110, 255),
    ];

    private int _attributeLightColorIndex;
    private LookTint? _customLightColor;
    private bool _attributeLightFlickers;

    /// <summary>Whether the attribute tool writes the blocked marker.</summary>
    public bool Blocked
    {
        get => _attributeBlocked;
        set
        {
            if (SetProperty(ref _attributeBlocked, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>Whether the attribute tool writes a bridge over the tile.</summary>
    public bool Bridge
    {
        get => _attributeBridge;
        set
        {
            if (SetProperty(ref _attributeBridge, value))
            {
                Stairs &= !value;
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>Whether the attribute tool writes stairs up to the bridge tiles that touch the tile.</summary>
    public bool Stairs
    {
        get => _attributeStairs;
        set
        {
            if (SetProperty(ref _attributeStairs, value))
            {
                Bridge &= !value;
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>The light the attribute tool writes. Zero emits no light.</summary>
    public int Light
    {
        get => _attributeLight;
        set
        {
            if (SetProperty(ref _attributeLight, Math.Clamp(value, 0, TileAttribute.MaxLightRadius)))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>The names of the light colours the attribute tool offers.</summary>
    public IReadOnlyList<string> LightColorOptions { get; } =
        ["Warm lamp", "White", "Cold blue", "Green", "Red", "Purple", "Keep the authored colour"];

    /// <summary>The chosen entry of <see cref="LightColorOptions"/>.</summary>
    public int LightColorIndex
    {
        get => _attributeLightColorIndex;
        set => SetProperty(ref _attributeLightColorIndex, Math.Clamp(value, 0, LightColors.Length));
    }

    /// <summary>Whether the light the attribute tool writes wavers like a flame.</summary>
    public bool LightFlickers
    {
        get => _attributeLightFlickers;
        set => SetProperty(ref _attributeLightFlickers, value);
    }

    /// <summary>The trigger name the attribute tool writes, or the empty string for none.</summary>
    public string Trigger
    {
        get => _attributeTrigger;
        set
        {
            if (SetProperty(ref _attributeTrigger, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>The attribute values the attribute tool and inspector will stage.</summary>
    public string Summary =>
        FormattableString.Invariant(
            $"attribute editor: blocked {Blocked} · bridge {Bridge} · stairs {Stairs} · light {Light} · trigger {(Trigger.Length == 0 ? "—" : Trigger)}");

    /// <summary>Stages the inspector's attribute values on the selected tile.</summary>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Apply()
    {
        if (_selected() is not { } tile)
        {
            _draft.Report("Select a tile before editing its attribute.");
            return false;
        }

        return Write(tile);
    }

    internal bool Write(TilePosition tile)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        // Merge into the authored attribute: Spawn, Warp, and the NPC mirror are authored data, so a
        // blocked/light/trigger edit must not erase them.
        TileAttribute current = MapEditFactory.ReadAttribute(_draft.Map, tile) ?? TileAttribute.Empty;
        TileAttribute merged = current with
        {
            Blocked = Blocked,
            Bridge = Bridge,
            Stairs = Stairs,
            Light = Light,
            LightColor = Light == 0
                ? null
                : LightColorIndex < LightColors.Length ? LightColors[LightColorIndex] : _customLightColor,
            LightFlickers = Light != 0 && LightFlickers,
            Trigger = Trigger,
        };

        TileAttribute? value = merged.IsEmpty ? null : merged;
        return _draft.Apply(MapEditFactory.SetAttribute(_draft.Map.Definition.Id, tile, value), coalesce: false);
    }

    /// <summary>Shows the values authored on a tile.</summary>
    internal void Load(TileAttribute? attribute)
    {
        Blocked = attribute?.Blocked ?? false;
        Bridge = attribute?.Bridge ?? false;
        Stairs = attribute?.Stairs ?? false;
        Light = attribute?.Light ?? 0;
        _customLightColor = attribute?.LightColor;
        var preset = Array.IndexOf(LightColors, attribute?.LightColor);
        LightColorIndex = preset >= 0 ? preset : LightColors.Length;
        LightFlickers = attribute?.LightFlickers ?? false;
        Trigger = attribute?.Trigger ?? string.Empty;
    }
}
