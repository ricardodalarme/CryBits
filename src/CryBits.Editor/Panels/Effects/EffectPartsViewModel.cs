using System.ComponentModel;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;
using CryBits.Editor.Ui.Controls;

namespace CryBits.Editor.Panels.Effects;

/// <summary>
/// The right panel of a visual effect: the list of its parts, the settings of the selected one only and
/// what belongs to the whole effect. It adds, removes and reorders parts through the form.
/// </summary>
public sealed class EffectPartsViewModel : ViewModelBase, IDisposable
{
    private static readonly Dictionary<EffectPartKind, string[]> SingleFields = new()
    {
        [EffectPartKind.Sound] = ["Sound", "SoundDelayMs"],
        [EffectPartKind.Hit] = ["HitStopMs", "PushPixels", "VictimFlashMs"],
        [EffectPartKind.Light] = ["LightRadius", "LightColor", "LightStartMs", "LightMs", "LightFlickers"],
        [EffectPartKind.Screen] = ["ShakePixels", "ShakeMs", "FlashOpacity", "FlashColor", "FlashMs"],
    };

    private readonly DefinitionForm _form;
    private readonly FormBodyViewModel _fields;
    private readonly Func<AssetId, string?>? _assetName;
    private readonly Func<IDisposable?> _undoGroup;
    private Guid _id;
    private FieldViewModel? _shown;

    internal EffectPartsViewModel(
        DefinitionForm form,
        FormBodyViewModel fields,
        SideStackViewModel side,
        Func<AssetId, string?>? assetName,
        Func<IDisposable?> undoGroup
    )
    {
        _form = form;
        _fields = fields;
        Side = side;
        _assetName = assetName;
        _undoGroup = undoGroup;
        _form.PropertyChanged += OnFormChanged;
        _form.EditStaged += OnEdited;
    }

    /// <summary>Raised when another part is shown.</summary>
    public event Action<EffectPartId?>? SelectionChanged;

    internal SideStackViewModel Side { get; }

    /// <summary>The parts of the effect.</summary>
    public IReadOnlyList<EffectPartRow> Rows
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>The part whose settings are shown.</summary>
    public EffectPartId? Selected { get; private set; }

    /// <summary>The title over the settings of the selected part.</summary>
    public string? PartTitle => Part?.Title;

    /// <summary>The names of the settings shown for the selected part.</summary>
    public IReadOnlyList<string> PartSettings => Part is null ? [] : [.. Part.Fields.Select(static x => x.Label)];

    /// <summary>The settings of the selected part.</summary>
    internal FormSectionViewModel? Part
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>What belongs to the effect and not to one part, such as its name and priority.</summary>
    internal FormSectionViewModel? Whole
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Whether the effect has nothing yet.</summary>
    public bool IsEmpty => Rows.Count == 0;

    internal AddMenuViewModel AddMenu =>
        new(
            "+ Add",
            "Add part",
            Enum.GetValues<EffectPartKind>()
                .Where(CanAdd)
                .Select(kind => ("Parts", $"{kind}", (Action)(() => AddPart(kind))))
        );

    /// <summary>Shows the settings of one part.</summary>
    public void Select(EffectPartId part)
    {
        Selected = part;
        Refresh();
        SelectionChanged?.Invoke(Selected);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _form.PropertyChanged -= OnFormChanged;
        _form.EditStaged -= OnEdited;
    }

    private VisualEffectDefinition? Effect => _form.Record as VisualEffectDefinition;

    private void OnFormChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DefinitionForm.Fields))
        {
            Refresh();
        }
    }

    private void OnEdited(object? sender, EventArgs e) => Refresh();

    private bool CanAdd(EffectPartKind kind) =>
        Effect is { } effect
        && kind switch
        {
            EffectPartKind.Picture => effect.Pictures.Length < VisualEffectDefinition.MaxPictures,
            EffectPartKind.Particles => effect.Particles.Length < VisualEffectDefinition.MaxParticleGroups,
            _ => !EffectPartId.Of(effect).Contains(new(kind)),
        };

    private ListFieldViewModel? List(EffectPartKind kind) =>
        _fields.Find(kind == EffectPartKind.Picture ? "Pictures" : "Particles") as ListFieldViewModel;

    /// <summary>Adds a part with a visible start value and selects it.</summary>
    public void AddPart(EffectPartKind kind)
    {
        if (!CanAdd(kind))
        {
            return;
        }

        if (kind is EffectPartKind.Picture or EffectPartKind.Particles)
        {
            if (List(kind) is not { } list)
            {
                return;
            }

            var count = list.Count;
            list.AddCommand.Execute(null);
            if (list.Count > count)
            {
                Select(new(kind, list.Count - 1));
            }

            return;
        }

        // A sound has no default, so its part is only shown until a file is chosen.
        var start = kind switch
        {
            EffectPartKind.Hit => ("HitStopMs", 60),
            EffectPartKind.Light => ("LightRadius", 3),
            EffectPartKind.Screen => ("ShakePixels", 2),
            _ => default,
        };
        if (start.Item1 is { } name)
        {
            _form.SetValue(name, start.Item2);
            _fields.Show();
        }

        Select(new(kind));
    }

    private void Move(EffectPartId part, int delta)
    {
        if (List(part.Kind) is { } list)
        {
            list.Move(part.Row, delta);
            Select(part with { Row = part.Row + delta });
        }
    }

    private void Remove(EffectPartId part)
    {
        if (Selected == part)
        {
            Selected = null;
        }

        if (part.IsRow)
        {
            List(part.Kind)?.Remove(part.Row);
        }
        else
        {
            using (_undoGroup())
            {
                Clear(part.Kind);
            }

            _fields.Show();
        }

        Refresh();
        SelectionChanged?.Invoke(Selected);
    }

    private void Clear(EffectPartKind kind)
    {
        switch (kind)
        {
            case EffectPartKind.Sound:
                _form.SelectReference("Sound", null);
                _form.SetValue("SoundDelayMs", 0);
                break;
            case EffectPartKind.Hit:
                _form.SetValue("HitStopMs", 0);
                _form.SetValue("PushPixels", 0);
                _form.SetValue("VictimFlashMs", 0);
                break;
            case EffectPartKind.Light:
                _form.SetValue("LightRadius", 0);
                break;
            default:
                _form.SetValue("ShakePixels", 0);
                _form.SetValue("FlashOpacity", 0);
                break;
        }
    }

    // A part that was emptied stays listed while it is the one being edited.
    private void Refresh()
    {
        if (Effect is not { } effect)
        {
            (Selected, _id, _shown) = (null, Guid.Empty, null);
            (Rows, Part, Whole) = ([], null, null);
            return;
        }

        var parts = EffectPartId.Of(effect);
        if (_id != _form.Id)
        {
            (_id, Selected, _shown) = (_form.Id, null, null);
            Whole = null;
        }

        if (Selected is { } old && !parts.Contains(old))
        {
            if (old.IsRow)
            {
                Selected = null;
            }
            else
            {
                parts.Add(old);
                parts.Sort(static (a, b) => a.Kind.CompareTo(b.Kind));
            }
        }

        var before = Selected;
        Selected ??= parts.Count > 0 ? parts[0] : null;
        ShowRows(effect, parts);
        ShowSettings();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(AddMenu));
        if (before != Selected)
        {
            SelectionChanged?.Invoke(Selected);
        }
    }

    private void ShowRows(VisualEffectDefinition effect, List<EffectPartId> parts)
    {
        Rows =
        [
            .. parts.Select(part => new EffectPartRow
            {
                Id = part,
                Summary = Summary(effect, part),
                IsSelected = part == Selected,
                CanMoveUp = part.IsRow && part.Row > 0,
                CanMoveDown =
                    part.IsRow
                    && part.Row
                        < (part.Kind == EffectPartKind.Picture ? effect.Pictures.Length : effect.Particles.Length) - 1,
                SelectCommand = new RelayCommand(() => Select(part)),
                MoveUpCommand = new RelayCommand(() => Move(part, -1)),
                MoveDownCommand = new RelayCommand(() => Move(part, 1)),
                RemoveCommand = new RelayCommand(() => Remove(part)),
            }),
        ];
    }

    private void ShowSettings()
    {
        Whole ??= WholeSection();
        if (Selected is not { } part)
        {
            (Part, _shown) = (null, null);
            return;
        }

        var first = part.IsRow ? List(part.Kind) : _fields.Find(SingleFields[part.Kind][0]);
        if (first is null)
        {
            return;
        }

        if (first is ListFieldViewModel list)
        {
            if (part.Row >= list.Rows.Count)
            {
                return;
            }

            (list.OneAtATime, list.AddElsewhere, list.ActionsElsewhere) = (true, true, true);
            list.SelectedRow = list.Rows[part.Row];
        }

        if (!ReferenceEquals(first, _shown) || Part?.Title != part.Title)
        {
            _shown = first;
            Part = new FormSectionViewModel(
                part.Title,
                part.IsRow ? [first] : [.. SingleFields[part.Kind].Select(name => _fields.Find(name)!)]
            );
        }
    }

    private FormSectionViewModel WholeSection()
    {
        var taken = SingleFields.Values.SelectMany(static names => names).Append("Pictures").Append("Particles");
        return new FormSectionViewModel(
            "Effect",
            [
                .. _form
                    .Fields.Select(static field => field.Name)
                    .Except(taken)
                    .Select(_fields.Find)
                    .OfType<FieldViewModel>(),
            ]
        );
    }

    private string Summary(VisualEffectDefinition effect, EffectPartId part) =>
        part.Kind switch
        {
            EffectPartKind.Picture => FormattableString.Invariant(
                $"{Name(effect.Pictures[part.Row].Picture)} {effect.Pictures[part.Row].Columns}×{effect.Pictures[part.Row].Rows}"
            ),
            EffectPartKind.Particles => FormattableString.Invariant($"{effect.Particles[part.Row].Count} pieces"),
            EffectPartKind.Sound => effect.Sound is { } sound ? Name(sound) : "choose a file",
            EffectPartKind.Hit => Words(
                (effect.HitStopMs > 0, "stop"),
                (effect.PushPixels > 0, "push"),
                (effect.VictimFlashMs > 0, "flash")
            ),
            EffectPartKind.Light => FormattableString.Invariant($"radius {effect.LightRadius}"),
            _ => Words((effect.ShakePixels > 0, "shake"), (effect.FlashOpacity > 0, "flash")),
        };

    private string Name(AssetId id) => _assetName?.Invoke(id) ?? "Missing file";

    private static string Words(params (bool Has, string Word)[] words) =>
        string.Join(", ", words.Where(static word => word.Has).Select(static word => word.Word));
}
