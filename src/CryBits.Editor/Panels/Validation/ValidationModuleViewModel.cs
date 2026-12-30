using System.Collections.ObjectModel;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Problems;

namespace CryBits.Editor.Panels.Validation;

/// <summary>
/// The Validation module: the shell's diagnostics, filtered, with the selected one explained.
/// </summary>
/// <remarks>
/// The module does not validate on its own. It delegates to the shell so every editor module shares one
/// validation pass, one cancellation token, and one diagnostics collection.
/// </remarks>
public sealed class ValidationModuleViewModel : EditorModuleViewModel
{
    private const string Elsewhere = "Other";

    private readonly Dictionary<DiagnosticItemViewModel, string> _moduleOf = [];
    private readonly List<ModuleFilter> _modules = [];
    private DiagnosticSeverity? _only;

    /// <summary>Creates the module.</summary>
    /// <param name="shell">The owning shell.</param>
    public ValidationModuleViewModel(ShellViewModel shell)
        : base(
            "validation",
            "Validation",
            "Review blocking errors and warnings, then jump to the document that produced them."
        )
    {
        Shell = shell;
        Severities = MakeSeverities([]);
    }

    /// <summary>The owning shell.</summary>
    public ShellViewModel Shell { get; }

    /// <summary>The problems that match the filters.</summary>
    public IReadOnlyList<DiagnosticItemViewModel> Problems
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>The severity choices.</summary>
    public IReadOnlyList<SeverityFilter> Severities
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The chosen severity.</summary>
    public SeverityFilter? Severity
    {
        get => Severities.FirstOrDefault(filter => filter.Only == _only);
        set
        {
            if (value is not null && value.Only != _only)
            {
                _only = value.Only;
                OnPropertyChanged();
                Filter();
            }
        }
    }

    /// <summary>The modules to filter by.</summary>
    public IReadOnlyList<ModuleFilter> Modules
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>Narrows the problems by message or location.</summary>
    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                Filter();
            }
        }
    } = string.Empty;

    /// <summary>How many definitions, maps and texts the check reads.</summary>
    public string EntriesChecked
    {
        get;
        private set => SetProperty(ref field, value);
    } = "0";

    /// <summary>When the draft was checked.</summary>
    public string CheckedText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Not checked yet";

    internal void Follow(ShellValidation checking)
    {
        checking.Published += (_, _) => Load(checking);
        Load(checking);
    }

    private void Load(ShellValidation checking)
    {
        _moduleOf.Clear();
        var others = Shell.Modules.Where(module => module != this).ToArray();
        foreach (var item in checking.Diagnostics)
        {
            _moduleOf[item] = item.Target is { } path
                ? others.FirstOrDefault(module => module.Handles(path))?.Title ?? Elsewhere
                : Elsewhere;
        }

        foreach (var title in others.Select(static module => module.Title).Append(Elsewhere))
        {
            if (_modules.All(filter => filter.Title != title))
            {
                _modules.Add(new ModuleFilter(title, Filter));
            }
        }

        foreach (var filter in _modules)
        {
            filter.Count = _moduleOf.Values.Count(title => title == filter.Title);
        }

        Modules = [.. _modules.Where(static filter => filter.Title != Elsewhere || filter.Count > 0)];
        Severities = MakeSeverities(checking.Diagnostics);
        OnPropertyChanged(nameof(Severity));
        EntriesChecked = CountEntries().ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        CheckedText = checking.CheckedAt is { } at
            ? FormattableString.Invariant($"Checked {at:HH:mm}")
            : "Not checked yet";
        Filter();
    }

    private void Filter()
    {
        var hidden = _modules.Where(static filter => !filter.IsShown).Select(static filter => filter.Title).ToHashSet();
        var search = Search.Trim();
        Problems =
        [
            .. Shell.Checking?.Diagnostics.Where(item =>
                (_only is null || item.Diagnostic.Severity == _only)
                && !hidden.Contains(_moduleOf.GetValueOrDefault(item, Elsewhere))
                && (
                    search.Length == 0
                    || item.Message.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || item.Location.Contains(search, StringComparison.OrdinalIgnoreCase)
                )
            )
                ?? [],
        ];
    }

    private int CountEntries()
    {
        if (Shell.Session?.TryGetDraftSnapshot(out var draft) != true)
        {
            return 0;
        }

        var texts = draft!.Localization.SortedLocales.Sum(locale =>
            draft.Localization.Locales[locale].SortedKeys.Length
        );
        return draft.Definitions.Catalogs.Sum(static catalog => catalog.Count) + draft.Maps.Items.Count + texts;
    }

    private static SeverityFilter[] MakeSeverities(ObservableCollection<DiagnosticItemViewModel> items) =>
        [
            new(null, items.Count),
            new(DiagnosticSeverity.Error, items.Count(static item => item.IsError)),
            new(
                DiagnosticSeverity.Warning,
                items.Count(static item => item.Diagnostic.Severity == DiagnosticSeverity.Warning)
            ),
        ];
}
