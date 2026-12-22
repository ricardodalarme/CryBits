using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Editors.ViewModels;
using System.Collections.Immutable;

namespace CryBits.Editors.Modules.Definitions;

/// <summary>
/// The typed item form.
/// </summary>
/// <remarks>
/// <para>
/// The form binds the editable scalar and reference fields of an <see cref="ItemDefinition"/> directly:
/// kinds and slots are enums, the icon is an <see cref="AssetReferencePicker"/>, and the class
/// restriction is a phantom-typed <see cref="ContentId{T}"/> picker. No field is addressed by a string
/// key.
/// </para>
/// <para>
/// Authoring an array field (attribute modifiers, potion effects) has no inline editor yet, so the form
/// preserves the value of the loaded definition. Replacing the whole definition through
/// <c>UpdateDefinitionEdit</c> would otherwise silently drop authored effects.
/// </para>
/// </remarks>
public sealed class ItemDefinitionFormViewModel : ViewModelBase
{
    private ContentId<ItemDefinition> _id = ContentId<ItemDefinition>.Empty;
    private string _nameKey = string.Empty;
    private string _descriptionKey = string.Empty;
    private ItemKind _kind = ItemKind.Consumable;
    private bool _stackable;
    private int _maxStack = 1;
    private EquipmentSlot? _equipSlot;
    private int _price;
    private long _potionExperience;
    private bool _isNew = true;
    private ImmutableArray<AttributeModifier> _modifiers = [];
    private ImmutableArray<PotionEffect> _potionEffects = [];
    private ImmutableArray<DefinitionFormIssue> _issues = [];
    private static readonly ImmutableArray<ItemKind> KindChoices =
        [ItemKind.Consumable, ItemKind.Equipment, ItemKind.Currency, ItemKind.Material, ItemKind.Quest];
    private static readonly ImmutableArray<EquipmentSlot?> SlotChoices =
        [null, EquipmentSlot.Weapon, EquipmentSlot.Armor, EquipmentSlot.Helmet, EquipmentSlot.Shield, EquipmentSlot.Boots, EquipmentSlot.Accessory];

    /// <summary>Creates the item form.</summary>
    public ItemDefinitionFormViewModel()
    {
        Icon = new AssetReferencePicker("Icon");
        RequiredClass = new DefinitionReferencePicker<ClassDefinition>("Required class", allowsNone: true);
    }

    /// <summary>The item kinds the kind picker offers.</summary>
    public IReadOnlyList<ItemKind> Kinds => KindChoices;

    /// <summary>The equipment slots the slot picker offers, with a leading "none" entry.</summary>
    public IReadOnlyList<EquipmentSlot?> EquipmentSlots => SlotChoices;

    /// <summary>The identity the form edits.</summary>
    public ContentId<ItemDefinition> Id => _id;

    /// <summary>Whether the definition does not exist in the draft yet.</summary>
    public bool IsNew => _isNew;

    /// <summary>The identity text.</summary>
    public string IdText => _id.Value.ToString("D");

    /// <summary>The localization key of the display name.</summary>
    public string NameKey
    {
        get => _nameKey;
        set => SetProperty(ref _nameKey, value);
    }

    /// <summary>The localization key of the description, or empty when absent.</summary>
    public string DescriptionKey
    {
        get => _descriptionKey;
        set => SetProperty(ref _descriptionKey, value);
    }

    /// <summary>The item icon picker.</summary>
    public AssetReferencePicker Icon { get; }

    /// <summary>The broad item category.</summary>
    public ItemKind Kind
    {
        get => _kind;
        set => SetProperty(ref _kind, value);
    }

    /// <summary>Whether identical items may share one inventory slot.</summary>
    public bool Stackable
    {
        get => _stackable;
        set => SetProperty(ref _stackable, value);
    }

    /// <summary>The maximum stack size.</summary>
    public int MaxStack
    {
        get => _maxStack;
        set => SetProperty(ref _maxStack, value);
    }

    /// <summary>The equipment slot, or <see langword="null"/> when the item is not equipment.</summary>
    public EquipmentSlot? EquipSlot
    {
        get => _equipSlot;
        set => SetProperty(ref _equipSlot, value);
    }

    /// <summary>The class restriction picker.</summary>
    public DefinitionReferencePicker<ClassDefinition> RequiredClass { get; }

    /// <summary>The base purchase price.</summary>
    public int Price
    {
        get => _price;
        set => SetProperty(ref _price, value);
    }

    /// <summary>The experience granted when the item is consumed.</summary>
    public long PotionExperience
    {
        get => _potionExperience;
        set => SetProperty(ref _potionExperience, value);
    }

    /// <summary>The number of authored attribute modifiers, preserved while the array editor is absent.</summary>
    public int ModifierCount => _modifiers.Length;

    /// <summary>The number of authored potion effects, preserved while the array editor is absent.</summary>
    public int PotionEffectCount => _potionEffects.Length;

    /// <summary>The form issues of the last load or build attempt.</summary>
    public ImmutableArray<DefinitionFormIssue> Issues => _issues;

    /// <summary>Loads a definition, or starts a new one when <paramref name="definition"/> is <see langword="null"/>.</summary>
    /// <param name="definition">The definition to edit, or <see langword="null"/> for a new one.</param>
    /// <param name="draft">The draft snapshot that supplies the picker catalogs.</param>
    /// <exception cref="ArgumentNullException"><paramref name="draft"/> is <see langword="null"/>.</exception>
    public void Load(ItemDefinition? definition, ContentSnapshot draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        Icon.Load(draft.Assets);
        RequiredClass.Load(draft.Definitions.Classes, draft.Localization);
        RequiredClass.Select(definition?.RequiredClass);

        if (definition is null)
        {
            _id = ContentId<ItemDefinition>.New();
            _isNew = true;
            NameKey = string.Empty;
            DescriptionKey = string.Empty;
            Icon.Select(null);
            Kind = ItemKind.Consumable;
            Stackable = false;
            MaxStack = 1;
            EquipSlot = null;
            Price = 0;
            PotionExperience = 0;
            _modifiers = [];
            _potionEffects = [];
        }
        else
        {
            _id = definition.Id;
            _isNew = false;
            NameKey = definition.Name.Value;
            DescriptionKey = definition.Description?.Value ?? string.Empty;
            Icon.Select(definition.Icon);
            Kind = definition.Kind;
            Stackable = definition.Stackable;
            MaxStack = definition.MaxStack;
            EquipSlot = definition.EquipSlot;
            Price = definition.Price;
            PotionExperience = definition.PotionExperience;
            _modifiers = definition.Modifiers;
            _potionEffects = definition.PotionEffects;
        }

        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(IdText));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(ModifierCount));
        OnPropertyChanged(nameof(PotionEffectCount));
        ClearIssues();
    }

    /// <summary>Builds the immutable definition from the form values.</summary>
    /// <param name="definition">The built definition when the form is complete.</param>
    /// <param name="issues">The form issues that blocked the build.</param>
    /// <returns><see langword="true"/> when the form produced a definition.</returns>
    public bool TryBuild(out ItemDefinition? definition, out ImmutableArray<DefinitionFormIssue> issues)
    {
        issues = SetIssues(CollectIssues());
        if (issues.Length > 0)
        {
            definition = null;
            return false;
        }

        try
        {
            definition = new ItemDefinition
            {
                Id = _id,
                Name = new LocalizationKey(NameKey.Trim()),
                Description = DescriptionKey.Trim().Length == 0
                    ? null
                    : new LocalizationKey(DescriptionKey.Trim()),
                Icon = Icon.SelectedId!.Value,
                Kind = Kind,
                Stackable = Stackable,
                MaxStack = MaxStack,
                EquipSlot = EquipSlot,
                RequiredClass = RequiredClass.SelectedId,
                Price = Price,
                PotionExperience = PotionExperience,
                Modifiers = _modifiers,
                PotionEffects = _potionEffects,
            };
            return true;
        }
        catch (ArgumentException exception)
        {
            var builder = CollectIssues();
            builder.Add(new DefinitionFormIssue(DefinitionFormIssue.InvalidValue, exception.Message));
            issues = SetIssues(builder);
            definition = null;
            return false;
        }
    }

    /// <summary>Marks the form as existing after its add edit was staged.</summary>
    public void MarkPersisted()
    {
        _isNew = false;
        OnPropertyChanged(nameof(IsNew));
    }

    private ImmutableArray<DefinitionFormIssue> SetIssues(ImmutableArray<DefinitionFormIssue>.Builder builder)
    {
        _issues = builder.ToImmutable();
        OnPropertyChanged(nameof(Issues));
        return _issues;
    }

    private void ClearIssues()
    {
        _issues = [];
        OnPropertyChanged(nameof(Issues));
    }

    private ImmutableArray<DefinitionFormIssue>.Builder CollectIssues()
    {
        var builder = ImmutableArray.CreateBuilder<DefinitionFormIssue>();
        if (NameKey.Trim().Length == 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.RequiredName,
                "An item requires a non-empty name localization key."));
        }

        if (Icon.SelectedId is not { IsEmpty: false })
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.RequiredAsset,
                "An item requires an icon asset."));
        }

        if (MaxStack < 1)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "The maximum stack size must be at least one."));
        }

        if (Price < 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "The item price must not be negative."));
        }

        if (PotionExperience < 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "The potion experience reward must not be negative."));
        }

        return builder;
    }
}
