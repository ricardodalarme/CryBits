using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Ui.Dialogs.Picking;

namespace CryBits.Editor.Panels.Definitions.Screen;

/// <summary>The fields of one definition form, laid out in sections.</summary>
internal sealed class FormBodyViewModel : ViewModelBase, IDisposable
{
    private readonly DefinitionForm _form;
    private readonly FieldContext _context;
    private readonly FormLayout _layout;
    private Dictionary<string, FieldViewModel> _fields = [];
    private Guid _id;

    public FormBodyViewModel(DefinitionForm form, FormLayout layout, FieldContext context)
    {
        _form = form;
        _layout = layout;
        _context = context;
        _form.PropertyChanged += OnFormChanged;
    }

    public IReadOnlyList<FormBlockViewModel> Blocks
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>Shows only the fields whose label has this in it.</summary>
    public string Filter
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                Judge();
            }
        }
    } = string.Empty;

    /// <summary>One field of the shown definition by its property name.</summary>
    public FieldViewModel? Find(string name) => _fields.GetValueOrDefault(name);

    public void Flush()
    {
        foreach (var field in _fields.Values.ToArray())
        {
            field.Flush();
        }
    }

    /// <summary>Brings the fields up to the form, building them anew for another definition.</summary>
    public void Show()
    {
        if (_form.Record is null)
        {
            Reset();
            return;
        }

        var names = _form.Fields.Select(static field => field.Name).ToArray();
        if (_id != _form.Id || names.Length != _fields.Count || !names.All(_fields.ContainsKey))
        {
            Build();
        }
        else
        {
            foreach (var field in _fields.Values)
            {
                field.Refresh();
            }
        }

        Judge();
    }

    public void Dispose()
    {
        _form.PropertyChanged -= OnFormChanged;
        Reset();
    }

    private void OnFormChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DefinitionForm.Fields))
        {
            Show();
        }
    }

    private void Reset()
    {
        foreach (var field in _fields.Values)
        {
            field.Detach();
        }

        _fields = [];
        _id = Guid.Empty;
        Blocks = [];
    }

    private void Build()
    {
        Reset();
        _id = _form.Id;
        _fields = _form.Fields.ToDictionary(field => field.Name, Create, StringComparer.Ordinal);

        var left = new List<string>(_form.Fields.Select(static field => field.Name));
        var blocks = new List<FormBlockViewModel>();
        foreach (var block in _layout.Blocks)
        {
            var first = Section(block.Left, left);
            var second = block.Right is null ? null : Section(block.Right, left);
            if (first.Fields.Count == 0 && second is { Fields.Count: > 0 })
            {
                (first, second) = (second, null);
            }

            if (first.Fields.Count > 0)
            {
                blocks.Add(new FormBlockViewModel(first, second is { Fields.Count: > 0 } ? second : null));
            }
        }

        foreach (var group in left.ToArray().GroupBy(name => _form.Field(name).Category, StringComparer.Ordinal))
        {
            blocks.Add(new FormBlockViewModel(new FormSectionViewModel(group.Key, [.. group.Select(Use)]), null));
        }

        Blocks = blocks;
    }

    private FieldViewModel Use(string name) => _fields[name];

    private FormSectionViewModel Section(SectionLayout layout, List<string> left)
    {
        var fields = new List<FieldViewModel>();
        foreach (var pattern in layout.Fields)
        {
            var names = pattern.EndsWith(".*", StringComparison.Ordinal)
                ? [.. left.Where(name => name.StartsWith(pattern[..^1], StringComparison.Ordinal))]
                : left.Where(name => name == pattern).ToArray();
            foreach (var name in names)
            {
                left.Remove(name);
                fields.Add(_fields[name]);
            }
        }

        return new FormSectionViewModel(layout.Title, fields) { PickTileCommand = PickTileFor(fields) };
    }

    // A section with FooPosition.X, FooPosition.Y and FooMap names one map cell.
    private AsyncRelayCommand? PickTileFor(List<FieldViewModel> fields)
    {
        var shown = _fields.Where(pair => fields.Contains(pair.Value)).Select(static pair => pair.Key).ToArray();
        var x = shown.FirstOrDefault(static name => name.EndsWith("Position.X", StringComparison.Ordinal));
        if (x is null)
        {
            return null;
        }

        var prefix = x[..^"Position.X".Length];
        var y = prefix + "Position.Y";
        var map = prefix + "Map";
        return shown.Contains(y) && shown.Contains(map) ? new AsyncRelayCommand(() => PickTileAsync(map, x, y)) : null;
    }

    private async Task PickTileAsync(string map, string x, string y)
    {
        if (_context.Dialogs() is not { } dialogs || _form.Record is not { } record)
        {
            return;
        }

        var current = _form.Field(map).Getter(record) as ReferenceChoice;
        var tile = new TilePosition(
            Convert.ToInt32(_form.Field(x).Getter(record), CultureInfo.InvariantCulture),
            Convert.ToInt32(_form.Field(y).Getter(record), CultureInfo.InvariantCulture)
        );
        var id = Guid.TryParse(current?.Id, out var guid) ? new MapId(guid) : default;
        if (await dialogs.PickTileAsync(id, tile).ConfigureAwait(true) is not { } picked)
        {
            return;
        }

        using (_context.UndoGroup())
        {
            _form.SelectReference(map, picked.Map.Value);
            _form.SetValue(x, picked.Tile.X);
            _form.SetValue(y, picked.Tile.Y);
        }

        Show();
    }

    private FieldViewModel Create(PropertyGridField field)
    {
        var name = field.Name;
        var range = field.Attributes.OfType<RangeAttribute>().FirstOrDefault();
        var binding = new FieldBinding
        {
            Name = field.DisplayName,
            Label = field.DisplayName,
            Help = field.Description,
            ValueType = field.ValueType,
            Choices = field.Choices is null ? null : () => _form.ChoicesOf(name),
            Columns = field.ListColumns is null ? null : () => _form.Field(name).ListColumns!,
            CanClear = field.CanClear,
            Minimum = Limit(range?.Minimum),
            Maximum = Limit(range?.Maximum),
            Unit = field.Unit,
            IsAsset = field.IsAsset,
            ColorAlpha = field.ColorAlpha,
            Read = () => _form.Record is null ? null : _form.Field(name).Getter(_form.Record),
            Write = value =>
            {
                _form.SetValue(name, value);
                Show();
            },
        };
        var context = _context with { Lists = _layout.Tables };
        return FieldViewModel.Create(binding, context);
    }

    private static decimal? Limit(object? limit) =>
        limit is null ? null : (decimal)Math.Clamp(Convert.ToDouble(limit, CultureInfo.InvariantCulture), -1e28, 1e28);

    // Members of an optional record stay hidden while it is off; the filter hides the rest.
    private void Judge()
    {
        foreach (var (name, field) in _fields)
        {
            var dot = name.LastIndexOf('.', StringComparison.Ordinal);
            var off = dot > 0 && _fields.GetValueOrDefault(name[..dot]) is FlagFieldViewModel { IsChecked: false };
            field.IsVisible = !off && field.Label.Contains(Filter, StringComparison.CurrentCultureIgnoreCase);
        }

        foreach (var block in Blocks)
        {
            block.Left.Changed();
            block.Right?.Changed();
        }
    }
}
