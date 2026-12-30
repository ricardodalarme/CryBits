using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>One editable value of a form, drawn by the template of its subclass.</summary>
internal abstract class FieldViewModel(FieldBinding binding) : ViewModelBase
{
    private object? _read;
    private bool _loaded;

    protected FieldBinding Binding { get; } = binding;

    public string Name => Binding.Name;

    public string Label => Binding.Label;

    /// <summary>Whether the field fills its section, whose header already names it.</summary>
    public bool IsBare { get; set; }

    public string? RowLabel => IsBare ? null : Label;

    /// <summary>The label column of the field's section, wide enough for its longest label.</summary>
    public double SectionLabelWidth { get; set; } = 110;

    public double LabelWidth => IsBare ? 0 : SectionLabelWidth;

    public string? Help => Binding.Help.Length == 0 ? null : Binding.Help;

    /// <summary>Why the typed value was refused.</summary>
    public string? Error
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool IsVisible
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    /// <summary>Whether the field is a cell of a table, where there is no room to spread out.</summary>
    public bool IsCell { get; set; }

    /// <summary>The width of the field as a cell of a table.</summary>
    public double CellWidth { get; set; } = 130;

    /// <summary>Shows the current value; typed text that was not committed yet stays unless the value changed.</summary>
    public void Refresh()
    {
        RefreshChoices();
        var value = Binding.Read();
        if (_loaded && Equals(value, _read))
        {
            return;
        }

        _loaded = true;
        _read = value;
        Error = null;
        Show(value);
    }

    /// <summary>Takes over choices that changed in the project.</summary>
    protected virtual void RefreshChoices() { }

    /// <summary>Writes what is typed but not written yet.</summary>
    public virtual void Flush() { }

    /// <summary>Stops writing: the form moved on to another definition.</summary>
    public virtual void Detach() => IsDetached = true;

    protected bool IsDetached { get; private set; }

    /// <summary>Puts a value on the control without writing it.</summary>
    protected abstract void Show(object? value);

    protected void Write(object? value)
    {
        if (IsDetached)
        {
            return;
        }

        try
        {
            Binding.Write(value);
            Error = null;
        }
        catch (ArgumentException exception)
        {
            // The parameter name the exception carries means nothing to a game maker.
            var cut = exception.Message.IndexOf(" (Parameter", StringComparison.Ordinal);
            Error = cut < 0 ? exception.Message : exception.Message[..cut];
        }
    }

    public static FieldViewModel Create(FieldBinding binding, FieldContext context)
    {
        var type = binding.ValueType;
        FieldViewModel field =
            binding.Columns is not null ? new ListFieldViewModel(binding, context)
            : binding.IsAsset || type == typeof(ReferenceChoice) && binding.Options is null && !IsEnumChoice(binding)
                ? new ReferenceFieldViewModel(binding, context)
            : type == typeof(ReferenceChoice) || binding.Options is not null || type.IsEnum && !IsFlags(type)
                ? new ChoiceFieldViewModel(binding)
            : type.IsEnum ? new FlagsFieldViewModel(binding)
            : type == typeof(bool) ? new FlagFieldViewModel(binding)
            : type == typeof(int) || type == typeof(long) ? new NumberFieldViewModel(binding)
            : binding.ColorAlpha is not null ? new ColorFieldViewModel(binding)
            : new TextFieldViewModel(binding);
        field.Refresh();
        return field;
    }

    // An optional enum is offered as choices whose identities are the enum names.
    private static bool IsEnumChoice(FieldBinding binding) =>
        binding.Choices?.Invoke() is { } choices
        && choices.Any(static choice => !choice.IsNone)
        && choices.All(static choice => choice.IsNone || !Guid.TryParse(choice.Id, out _));

    private static bool IsFlags(Type type) => type.IsDefined(typeof(FlagsAttribute), inherit: false);
}
