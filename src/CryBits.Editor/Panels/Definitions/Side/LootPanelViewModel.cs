using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Rules;
using CryBits.Core.Determinism;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>Rolls the loot of an NPC many times.</summary>
internal sealed class LootPanelViewModel : SidePanelViewModel
{
    private NpcDefinition? _source;
    private ContentSnapshot? _draft;
    private ulong _seed = 1;

    public LootPanelViewModel()
    {
        RollCommand = new RelayCommand(() => Roll(Times));
        RollOnceCommand = new RelayCommand(() => Roll(1));
    }

    public int Times
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 1, 1_000_000));
    } = 10_000;

    public RelayCommand RollCommand { get; }

    public RelayCommand RollOnceCommand { get; }

    public IReadOnlyList<LootBar> Bars
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public string Summary
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public override void Refresh(object? definition, ContentSnapshot draft)
    {
        // Another definition: the old result says nothing about it.
        if (!ReferenceEquals(definition, _source))
        {
            Bars = [];
            Summary = string.Empty;
        }

        _source = definition as NpcDefinition;
        _draft = draft;
        IsVisible = _source is not null;
    }

    private void Roll(int times)
    {
        if (_draft is not { } draft || _source is not { } npc)
        {
            return;
        }

        var multiplier = draft.Rules.Loot.GlobalChanceMultiplierPerMille;
        void Source(ref DeterministicRandom random, ICollection<LootResult> results) =>
            LootRoller.Roll(npc, ref random, multiplier, null, results);

        // One roll is a new one every press; many rolls give the same answer for the same NPC.
        var tallies = LootTest.Run(times, times == 1 ? _seed++ : 1, Source);
        Bars =
        [
            .. tallies.Select(tally => new LootBar(
                draft.Definitions.Items.TryGet(tally.Item, out var item)
                    ? DefinitionLabel.For(item.Id.Value, item.Name, draft.Localization)
                    : "missing item",
                times == 1
                    ? tally.Amount.ToString(CultureInfo.InvariantCulture)
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"{tally.Uses * 100.0 / times:0.0}%, {(double)tally.Amount / times:0.00} per roll"
                    ),
                times == 1 ? 1 : (double)tally.Uses / times
            )),
        ];
        Summary =
            Bars.Count == 0
                ? "Nothing drops."
                : string.Create(CultureInfo.InvariantCulture, $"{times:N0} rolls, conditions treated as met");
    }
}
