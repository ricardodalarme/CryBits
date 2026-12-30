using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>A reference to a picture, sound, map or definition, picked in a searchable dialog.</summary>
internal sealed class ReferenceFieldViewModel : FieldViewModel
{
    private readonly FieldContext _context;

    public ReferenceFieldViewModel(FieldBinding binding, FieldContext context)
        : base(binding)
    {
        _context = context;
        ChooseCommand = new AsyncRelayCommand(ChooseAsync);
        ClearCommand = new RelayCommand(() => Pick(ReferenceChoice.None));
    }

    public ReferenceChoice Value
    {
        get;
        private set => SetProperty(ref field, value);
    } = ReferenceChoice.None;

    public string ChooseName => $"{Name}: choose";

    public string ClearName => $"Clear {Name}";

    public bool CanClear => Binding.CanClear && !Value.IsNone;

    public AsyncRelayCommand ChooseCommand { get; }

    public RelayCommand ClearCommand { get; }

    protected override void Show(object? value)
    {
        Value = value as ReferenceChoice ?? ReferenceChoice.None;
        OnPropertyChanged(nameof(CanClear));
    }

    private async Task ChooseAsync()
    {
        if (_context.Dialogs() is not { } dialogs || Binding.Choices is null)
        {
            return;
        }

        PickerItem[] items =
        [
            .. Binding
                .Choices()
                .Where(static choice => !choice.IsNone)
                .Select(static choice => new PickerItem(choice.Id!, choice.Label, ThumbnailPath: choice.ThumbnailPath)),
        ];
        var title = $"Choose {Label}";
        PickerDialog dialog = Binding.IsAsset
            ? new AssetPickerDialog(items, Value.Id) { Title = title, PrimaryText = "Choose" }
            : new EntityPickerDialog(items, Value.Id) { Title = title, PrimaryText = "Choose" };
        if (await dialogs.ShowAsync(dialog).ConfigureAwait(true) is { } picked)
        {
            Pick(new ReferenceChoice(picked.Id, picked.Name, picked.ThumbnailPath));
        }
    }

    private void Pick(ReferenceChoice choice)
    {
        Write(choice);
        if (Error is null)
        {
            Show(choice);
        }
    }
}
