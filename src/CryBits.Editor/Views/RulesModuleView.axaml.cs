using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using CryBits.Content.Formulas;
using CryBits.Editor.Panels.Rules;

namespace CryBits.Editor.Views;

/// <summary>The Rules module: every number of <c>rules.json</c> and the combat damage formula.</summary>
public sealed partial class RulesModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public RulesModuleView() => AvaloniaXamlLoader.Load(this);

    private void OnFormulaKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is RulesEditorViewModel vm)
        {
            vm.CommitDamageFormula();
            e.Handled = true;
        }
    }

    private void OnFormulaLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RulesEditorViewModel vm)
        {
            vm.CommitDamageFormula();
        }
    }

    private void OnApplyFormulaClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RulesEditorViewModel vm)
        {
            vm.CommitDamageFormula();
        }
    }

    private void OnCompletionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RulesEditorViewModel vm
            && sender is Button { DataContext: FormulaCompletion completion })
        {
            vm.InsertCompletion(completion);
            if (this.FindControl<TextBox>("DamageFormulaBox") is { } box)
            {
                box.Focus();
                box.CaretIndex = vm.DamageFormulaInput.Length;
            }
        }
    }

    private void OnRollHitClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        (DataContext as CryBits.Editor.Panels.Rules.RulesEditorViewModel)?.RollHit();
}
