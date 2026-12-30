using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>One of a closed set of values: side by side when there are few, else in a drop-down.</summary>
internal sealed class ChoiceFieldViewModel : FieldViewModel
{
    private const int SideBySide = 5;
    private ChoiceOption? _selected;

    public ChoiceFieldViewModel(FieldBinding binding)
        : base(binding)
    {
        Options = Read();
    }

    public IReadOnlyList<ChoiceOption> Options
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool IsSegmented => !IsCell && Options.Count <= SideBySide;

    public bool IsDropDown => !IsSegmented;

    // Only the control in use has the name, so that it can be found by it.
    public string? SegmentedName => IsSegmented ? Name : null;

    public string? DropDownName => IsDropDown ? Name : null;

    public ChoiceOption? Selected
    {
        get => _selected;
        set
        {
            // A list being rebuilt reports no choice for a moment.
            if (value is not null && SetProperty(ref _selected, value))
            {
                Write(value.Value);
            }
        }
    }

    protected override void RefreshChoices()
    {
        var next = Read();
        if (Options is null || next.SequenceEqual(Options))
        {
            return;
        }

        var current = _selected?.Value;
        Options = next;
        Show(current);
    }

    protected override void Show(object? value)
    {
        _selected = Options.FirstOrDefault(option => Equals(option.Value, value)) ?? Options.FirstOrDefault();
        OnPropertyChanged(nameof(Selected));
    }

    private ChoiceOption[] Read()
    {
        var values = Binding.Options
            ?? Binding.Choices?.Invoke().Cast<object>()
            ?? Enum.GetValues(Binding.ValueType).Cast<object>();
        return [.. values.Select(static value => new ChoiceOption(LabelOf(value), value))];
    }

    private static string LabelOf(object value) =>
        value is Enum ? DefinitionFormSchema.Humanize(value.ToString()!)
        : value is ReferenceChoice choice ? DefinitionFormSchema.Humanize(choice.Label)
        : value.ToString() ?? string.Empty;
}
