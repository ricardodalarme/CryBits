using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    private readonly DefinitionForm _rules = new(typeof(ItemDefinition));
    private readonly Func<AssetId, string?>? _assetName;
    private IProjectSession? _session;
    private ContentSnapshot? _draft;
    private bool _loading;
    private int _page;
    private int _line = -1;
    private ImmutableArray<EventLine> _lines = [];
    private ImmutableArray<AssetId> _pictures = [];
    private ImmutableArray<AssetId> _sounds = [];
    private ImmutableArray<AssetId> _tracks = [];
    private ImmutableArray<ContentId<EventDefinition>> _shared = [];
    private ImmutableArray<ContentId<ShopDefinition>> _shops = [];
    private ImmutableArray<ContentId<BankDefinition>> _banks = [];
    private ImmutableArray<ContentId<CraftingStationDefinition>> _stations = [];
    private ImmutableArray<ContentId<CutsceneDefinition>> _scenes = [];
    private ImmutableArray<ContentId<NpcDefinition>> _npcs = [];
    private ImmutableArray<ContentId<VisualEffectDefinition>> _visuals = [];

    /// <summary>The columns of a condition list.</summary>
    public IReadOnlyList<PropertyGridListColumn> ConditionColumns { get; private set; } = [];

    /// <summary>The columns of an effect list.</summary>
    public IReadOnlyList<PropertyGridListColumn> EffectColumns { get; private set; } = [];

    private PropertyGridListValue ConditionValue(ImmutableArray<Condition> conditions) =>
        (PropertyGridListValue)
            _rules.GridValue(
                ConditionList with
                {
                    Getter = _ => ConditionRow.From(conditions, _vocabulary),
                },
                conditions
            )!;

    private PropertyGridListValue EffectValue(ImmutableArray<Effect> effects) =>
        (PropertyGridListValue)
            _rules.GridValue(EffectList with { Getter = _ => EffectRow.From(effects, _vocabulary) }, effects)!;

    private ImmutableArray<Condition> ConditionsOf(PropertyGridListValue value) =>
        ConditionRow.Build(
            (ImmutableArray<ConditionRow>)
                _rules.ModelValue(
                    ConditionList with
                    {
                        Getter = static _ => ImmutableArray<ConditionRow>.Empty,
                    },
                    value,
                    value
                )!
        );

    private ImmutableArray<Effect> EffectsOf(PropertyGridListValue value) =>
        EffectRow.Build(
            (ImmutableArray<EffectRow>)
                _rules.ModelValue(
                    EffectList with
                    {
                        Getter = static _ => ImmutableArray<EffectRow>.Empty,
                    },
                    value,
                    value
                )!
        );

    /// <summary>The builder of the conditions of the page.</summary>
    internal ListFieldViewModel PageConditionsField { get; }

    /// <summary>The builder of the conditions of the selected command.</summary>
    internal ListFieldViewModel ConditionsField { get; }

    /// <summary>The builder of the effects of the selected command.</summary>
    internal ListFieldViewModel EffectsField { get; }

    // The shared list builder, so that rules are added and edited as everywhere else.
    private static ListFieldViewModel RuleList(
        string label,
        Func<IReadOnlyList<PropertyGridListColumn>> columns,
        Func<PropertyGridListValue> read,
        Action<PropertyGridListValue> write
    )
    {
        var binding = new FieldBinding
        {
            Name = label,
            Label = label,
            ValueType = typeof(PropertyGridListValue),
            Columns = columns,
            Read = () => read(),
            Write = value => write((PropertyGridListValue)value!),
        };
        var context = new FieldContext(static () => null, new Dictionary<string, TableStyle>());
        return new ListFieldViewModel(binding, context) { IsBare = true };
    }

    // Called once the draft and the selection are known, and after every change.
    private void ShowRules()
    {
        if (ConditionColumns.Count == 0)
        {
            return;
        }

        PageConditionsField.Refresh();
        ConditionsField.Refresh();
        EffectsField.Refresh();
    }
}
