using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Definitions;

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
/// </remarks>
public sealed class ItemDefinitionFormViewModel : ViewModelBase
{
    private ContentId<ItemDefinition> _id = ContentId<ItemDefinition>.Empty;
    private string _name = string.Empty;
    private LocalizationKey? _nameKey;
    private string _description = string.Empty;
    private LocalizationKey? _descriptionKey;
    private ItemKind _kind = ItemKind.Consumable;
    private bool _stackable;
    private int _maxStack = 1;
    private EquipmentSlot? _equipSlot;
    private int _price;
    private long _potionExperience;
    private bool _isNew = true;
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

    /// <summary>The texts of the form.</summary>
    public FormText Text { get; } = new();

    /// <summary>The display name.</summary>
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    /// <summary>The description, or empty.</summary>
    public string Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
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

    /// <summary>The attributes the item changes while equipped.</summary>
    public RowList<ModifierRow> Modifiers { get; } = new(static remove => new ModifierRow(remove));

    /// <summary>What using the item restores.</summary>
    public RowList<EffectRow> PotionEffects { get; } = new(static remove => new EffectRow(remove));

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

        Text.Load(draft.Localization);
        _nameKey = definition?.Name;
        _descriptionKey = definition?.Description;
        if (definition is null)
        {
            _id = ContentId<ItemDefinition>.New();
            _isNew = true;
            Name = string.Empty;
            Description = string.Empty;
            Icon.Select(null);
            Kind = ItemKind.Consumable;
            Stackable = false;
            MaxStack = 1;
            EquipSlot = null;
            Price = 0;
            PotionExperience = 0;
        }
        else
        {
            _id = definition.Id;
            _isNew = false;
            Name = Text.Read(definition.Name);
            Description = Text.Read(definition.Description);
            Icon.Select(definition.Icon);
            Kind = definition.Kind;
            Stackable = definition.Stackable;
            MaxStack = definition.MaxStack;
            EquipSlot = definition.EquipSlot;
            Price = definition.Price;
            PotionExperience = definition.PotionExperience;
        }

        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(IdText));
        OnPropertyChanged(nameof(IsNew));
        Modifiers.Clear();
        foreach (var modifier in definition?.Modifiers ?? [])
        {
            var row = Modifiers.Add();
            (row.Kind, row.Amount) = (modifier.Kind, modifier.Amount);
        }

        PotionEffects.Clear();
        foreach (var effect in definition?.PotionEffects ?? [])
        {
            var row = PotionEffects.Add();
            (row.Vital, row.Amount, row.DurationTicks) = (effect.Vital, effect.Amount, effect.DurationTicks);
        }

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
            Text.Begin();
            definition = new ItemDefinition
            {
                Id = _id,
                Name = Text.Write(_nameKey, Name, "item", "name")!.Value,
                Description = Text.Write(_descriptionKey, Description, "item", "description"),
                Icon = Icon.SelectedId!.Value,
                Kind = Kind,
                Stackable = Stackable,
                MaxStack = MaxStack,
                EquipSlot = EquipSlot,
                RequiredClass = RequiredClass.SelectedId,
                Price = Price,
                PotionExperience = PotionExperience,
                Modifiers = [.. Modifiers.Rows.Select(static row => new AttributeModifier(row.Kind, row.Amount))],
                PotionEffects = [.. PotionEffects.Rows.Select(static row => new PotionEffect(row.Vital, row.Amount, row.DurationTicks))],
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
        if (Name.Trim().Length == 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.RequiredName,
                "An item requires a non-empty name."));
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
