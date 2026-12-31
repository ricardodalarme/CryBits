using System.Globalization;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>A whole number. The control refuses what does not fit and keeps it to be corrected.</summary>
internal sealed class NumberFieldViewModel : FieldViewModel
{
    private decimal? _shown;

    public NumberFieldViewModel(FieldBinding binding)
        : base(binding)
    {
        var wide = binding.ValueType == typeof(long);
        Minimum = Math.Max(
            binding.Minimum ?? (wide ? long.MinValue : int.MinValue),
            wide ? long.MinValue : int.MinValue
        );
        Maximum = Math.Min(
            binding.Maximum ?? (wide ? long.MaxValue : int.MaxValue),
            wide ? long.MaxValue : int.MaxValue
        );
        CommitCommand = new RelayCommand(Flush);
    }

    public FormUnit Unit => Binding.Unit;

    public decimal Minimum { get; }

    public decimal Maximum { get; }

    public decimal? Value
    {
        get;
        set => SetProperty(ref field, value);
    }

    public RelayCommand CommitCommand { get; }

    public override void Flush()
    {
        if (Value is not { } value || value == _shown)
        {
            return;
        }

        var whole = decimal.Truncate(value);
        Write(Binding.ValueType == typeof(long) ? decimal.ToInt64(whole) : (object)decimal.ToInt32(whole));
        if (Error is null)
        {
            _shown = value;
        }
    }

    protected override void Show(object? value)
    {
        _shown = Convert.ToDecimal(value ?? 0, CultureInfo.InvariantCulture);
        Value = _shown;
    }
}
