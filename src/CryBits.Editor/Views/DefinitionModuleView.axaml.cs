using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.PropertyGrid.Controls;
using Avalonia.Threading;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Views;

/// <summary>
/// The Definitions module: generated definition forms and the dialogue node editor.
/// </summary>
public sealed partial class DefinitionModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public DefinitionModuleView()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<PropertyGrid>("DefinitionPropertyGrid") is { } grid)
        {
            PropertyGridEditors.Install(grid);
        }

        AddHandler(LostFocusEvent, OnDialogueLostFocus);
        AddHandler(KeyDownEvent, OnDialogueKeyDown);
        AddHandler(SelectingItemsControl.SelectionChangedEvent, OnDialogueSelectionChanged);
        AddHandler(Button.ClickEvent, OnDialogueClick);
        if (this.FindControl<TabControl>("DefinitionKinds") is { } kinds)
        {
            // Added here, not when the module arrives: a tab control holds selection changes back while
            // its data context changes, and would then report its own first tab as the maker's choice.
            foreach (var kind in DefinitionEditorViewModel.BuiltInKinds)
            {
                kinds.Items.Add(new TabItem { Header = kind.Title, Tag = kind });
            }

            kinds.SelectionChanged += OnKindSelectionChanged;
        }

        DataContextChanged += OnModuleDataContextChanged;
    }

    private bool _commitQueued;
    private bool _syncingKinds;
    private DefinitionEditorViewModel? _observedModule;

    private DefinitionEditorViewModel? Module => DataContext as DefinitionEditorViewModel;

    private void OnModuleDataContextChanged(object? sender, EventArgs e)
    {
        if (_observedModule is not null)
        {
            _observedModule.PropertyChanged -= OnModulePropertyChanged;
        }

        _observedModule = Module;
        if (_observedModule is not null)
        {
            _observedModule.PropertyChanged += OnModulePropertyChanged;
        }

        RebuildKinds();
    }

    private void OnModulePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DefinitionEditorViewModel.Kinds) or nameof(DefinitionEditorViewModel.SelectedKindIndex))
        {
            RebuildKinds();
        }
    }

    private void RebuildKinds()
    {
        if (this.FindControl<TabControl>("DefinitionKinds") is not { } tabs)
        {
            return;
        }

        var module = Module;
        var builtInCount = DefinitionEditorViewModel.BuiltInKinds.Count;
        var extraKinds = module is null ? [] : module.Kinds.Skip(builtInCount).ToArray();
        var existing = tabs.Items.OfType<TabItem>().Skip(builtInCount)
            .Select(static tab => tab.Header?.ToString() ?? string.Empty)
            .ToArray();
        var wanted = extraKinds.Select(static kind => kind.Title).ToArray();

        _syncingKinds = true;
        try
        {
            if (!existing.SequenceEqual(wanted, StringComparer.Ordinal))
            {
                for (var index = tabs.Items.Count - 1; index >= builtInCount; index--)
                {
                    tabs.Items.RemoveAt(index);
                }

                foreach (var kind in extraKinds)
                {
                    tabs.Items.Add(new TabItem
                    {
                        Header = kind.Title,
                        Tag = kind,
                    });
                }
            }

            if (module is not null && module.SelectedKindIndex >= 0 &&
                module.SelectedKindIndex < tabs.ItemCount &&
                tabs.SelectedIndex != module.SelectedKindIndex)
            {
                tabs.SelectedIndex = module.SelectedKindIndex;
            }
        }
        finally
        {
            _syncingKinds = false;
        }
    }

    private void OnKindSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingKinds || Module is not { } module || sender is not TabControl tabs || tabs.SelectedIndex < 0)
        {
            return;
        }

        if (tabs.SelectedIndex < module.Kinds.Count && module.SelectedKindIndex != tabs.SelectedIndex)
        {
            module.SelectedKindIndex = tabs.SelectedIndex;
        }
    }

    private void OnDialogueLostFocus(object? sender, RoutedEventArgs e)
    {
        if (Module is { IsDialogueKind: true })
        {
            ScheduleCommit();
        }
    }

    private void OnDialogueKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Module is not { IsDialogueKind: true } || e.Source is not TextBox)
        {
            return;
        }

        e.Handled = true;
        ScheduleCommit();
    }

    private void OnDialogueSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Module is { IsDialogueKind: true })
        {
            ScheduleCommit();
        }
    }

    private void OnDialogueClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (Module is { IsDialogueKind: true })
        {
            ScheduleCommit();
        }
    }

    private void ScheduleCommit()
    {
        if (_commitQueued)
        {
            return;
        }

        _commitQueued = true;
        // Let the bound row property receive the control's new value before staging the edit.
        Dispatcher.UIThread.Post(
            () =>
            {
                _commitQueued = false;
                if (Module is { IsDialogueKind: true } module && !module.DialogueForm.IsApplying)
                {
                    module.CommitActive();
                }
            },
            DispatcherPriority.Background);
    }
}
