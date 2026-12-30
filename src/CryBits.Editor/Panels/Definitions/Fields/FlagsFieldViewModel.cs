using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>An enum whose flags combine into one value, one check box per flag.</summary>
internal sealed class FlagsFieldViewModel : FieldViewModel
{
    public FlagsFieldViewModel(FieldBinding binding)
        : base(binding)
    {
        var items = new List<FlagItemViewModel>();
        foreach (var flag in Enum.GetValues(binding.ValueType).Cast<object>())
        {
            var bits = FlagsFieldControl.ToBits(flag);
            if (bits == 0 || (bits & (bits - 1)) != 0)
            {
                continue;
            }

            var label = DefinitionFormSchema.Humanize(Enum.GetName(binding.ValueType, flag) ?? flag.ToString()!);
            items.Add(new FlagItemViewModel($"{binding.Name} {label}", label, bits, Commit));
        }

        Items = items;
    }

    public IReadOnlyList<FlagItemViewModel> Items { get; }

    protected override void Show(object? value)
    {
        var bits = value is null ? 0UL : FlagsFieldControl.ToBits(value);
        foreach (var item in Items)
        {
            item.Show(bits);
        }
    }

    private void Commit()
    {
        var bits = Items.Where(static item => item.IsChecked).Aggregate(0UL, static (all, item) => all | item.Bits);
        Write(FlagsFieldControl.FromBits(Binding.ValueType, bits));
    }
}
