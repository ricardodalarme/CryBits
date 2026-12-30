using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>The stats of a class at a chosen level and gear. Nothing here is saved.</summary>
internal sealed class ClassStatsPanelViewModel : SidePanelViewModel
{
    private static readonly GearChoice Nothing = new(null, "None");
    private ClassDefinition? _hero;
    private ContentSnapshot? _draft;

    public int Level
    {
        get;
        set
        {
            if (SetProperty(ref field, Math.Clamp(value, 1, 999)))
            {
                Compute();
            }
        }
    } = 1;

    public IReadOnlyList<GearChoice> Weapons
    {
        get;
        private set => SetProperty(ref field, value);
    } = [Nothing];

    public IReadOnlyList<GearChoice> Armors
    {
        get;
        private set => SetProperty(ref field, value);
    } = [Nothing];

    public GearChoice Weapon
    {
        get;
        set
        {
            if (value is not null && SetProperty(ref field, value))
            {
                Compute();
            }
        }
    } = Nothing;

    public GearChoice Armor
    {
        get;
        set
        {
            if (value is not null && SetProperty(ref field, value))
            {
                Compute();
            }
        }
    } = Nothing;

    public IReadOnlyList<Fact> Facts
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public override void Refresh(object? definition, ContentSnapshot draft)
    {
        _hero = definition as ClassDefinition;
        _draft = draft;
        var weapons = Gear(draft, static item => item.EquipSlot == EquipmentSlot.Weapon);
        var armors = Gear(draft, static item => item.EquipSlot is { } slot && slot != EquipmentSlot.Weapon);
        if (!weapons.SequenceEqual(Weapons) || !armors.SequenceEqual(Armors))
        {
            Weapons = weapons;
            Armors = armors;
            Weapon = weapons.FirstOrDefault(choice => choice.Id == Weapon.Id) ?? Nothing;
            Armor = armors.FirstOrDefault(choice => choice.Id == Armor.Id) ?? Nothing;
        }

        Compute();
    }

    private static List<GearChoice> Gear(ContentSnapshot draft, Func<ItemDefinition, bool> fits) =>
        [
            Nothing,
            .. draft
                .Definitions.Items.Items.Where(fits)
                .Select(item => new GearChoice(
                    item.Id.Value,
                    DefinitionLabel.For(item.Id.Value, item.Name, draft.Localization)
                )),
        ];

    private void Compute()
    {
        IsVisible = _hero is not null;
        if (_hero is not { } hero || _draft is not { } draft)
        {
            Facts = [];
            return;
        }

        var worn = draft.Definitions.Items.Items.Where(item => item.Id.Value == Weapon.Id || item.Id.Value == Armor.Id);
        var values = StatEstimate.Of(draft, hero, Level, worn);
        List<Fact> facts =
        [
            new("HP", Text(StatEstimate.MaxHp(hero, values))),
            new("MP", Text(StatEstimate.MaxMp(hero, values))),
        ];
        facts.AddRange(
            values
                .Where(static pair => pair.Key != "level")
                .Select(pair => new Fact(StatNames.Of(draft, pair.Key), Text(pair.Value)))
        );
        Facts = facts;
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
