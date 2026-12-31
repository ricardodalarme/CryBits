using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.PropertyGrid.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>Brings the control that edits a validation path into view, focused and highlighted.</summary>
/// <remarks>
/// Form fields and list rows are found by their view models. A hand-made view names its controls with
/// <c>FieldReveal.Field</c>; a dotted name such as <c>pages.conditions</c> must follow on in the path.
/// </remarks>
public sealed class FieldReveal : AvaloniaObject
{
    /// <summary>The path names a control edits.</summary>
    public static readonly AttachedProperty<string?> FieldProperty = AvaloniaProperty.RegisterAttached<
        FieldReveal,
        Control,
        string?
    >("Field");

    private const string Class = "revealed";

    /// <summary>Gets the path names a control edits.</summary>
    /// <param name="control">The control.</param>
    public static string? GetField(Control control) => control.GetValue(FieldProperty);

    /// <summary>Sets the path names a control edits.</summary>
    /// <param name="control">The control.</param>
    /// <param name="value">The names.</param>
    public static void SetField(Control control, string? value) => control.SetValue(FieldProperty, value);

    /// <summary>Shows the closest control to the path, or does nothing when no control answers to it.</summary>
    /// <param name="root">Where to look.</param>
    /// <param name="path">The field.</param>
    public static async Task ShowAsync(Visual root, ValidationPath path)
    {
        Found? found = null;
        // Selecting a row can open the fields under it, so the search runs again after each selection.
        for (var pass = 0; pass < 4; pass++)
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            found = Find(root, path);
            if (found is null)
            {
                continue; // The screen may still be building.
            }

            if (found is not { Row: { IsSelected: false } row } || found.Step >= path.Steps.Length - 1)
            {
                break;
            }

            row.SelectCommand.Execute(null);
        }

        if (found is null)
        {
            return;
        }

        var control = found.Control;
        if (control is ListBox { SelectedIndex: >= 0 } list)
        {
            control = list.ContainerFromIndex(list.SelectedIndex) ?? control;
        }

        control.BringIntoView();
        var focus = control
            .GetSelfAndVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(static c =>
                c is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true }
            );
        focus?.Focus(NavigationMethod.Tab);
        Highlight(control);
    }

    private static void Highlight(Control control)
    {
        if (AdornerLayer.GetAdornerLayer(control) is not { } layer)
        {
            return;
        }

        var frame = new Border
        {
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(4),
            IsHitTestVisible = false,
        };
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("NoxAccentBrush"));
        AdornerLayer.SetAdornedElement(frame, control);
        layer.Children.Add(frame);
        control.Classes.Add(Class);
        DispatcherTimer.RunOnce(
            () =>
            {
                layer.Children.Remove(frame);
                control.Classes.Remove(Class);
            },
            TimeSpan.FromSeconds(2)
        );
    }

    private static Found? Find(Visual root, ValidationPath path)
    {
        Found? best = null;
        var bestScore = -1;
        Walk(root, -1, named: false, anchored: false, score: 0, row: null);
        return best;

        void Walk(Visual visual, int step, bool named, bool anchored, int score, ListRowViewModel? row)
        {
            if (visual is Control control)
            {
                if (!control.IsVisible)
                {
                    return;
                }

                var changed =
                    control.DataContext is { } context
                    && !ReferenceEquals(context, (control.GetVisualParent() as Control)?.DataContext);
                if (GetField(control) is { } field)
                {
                    var next = Match(field.Split('.'), step);
                    if (next < 0)
                    {
                        // A dotted name says where the control belongs: elsewhere, nothing under it counts.
                        if (field.Contains('.', StringComparison.Ordinal))
                        {
                            return;
                        }
                    }
                    else
                    {
                        step = next;
                        named = true;
                        // The field right under it is the anchored one, whatever the form calls it.
                        anchored = true;
                        score = step * 2;
                    }
                }
                else if (changed && control.DataContext is ListCell cell)
                {
                    // A cell's field is named for the screen reader; the column has the member name.
                    var next = Match([cell.Column.Name], step);
                    named = anchored = next >= 0;
                    if (named)
                    {
                        step = next;
                        score = step * 2;
                    }
                }
                else if (changed && control.DataContext is FieldViewModel model)
                {
                    var next = Match([model.Name], step);
                    named = next >= 0 || anchored;
                    anchored = false;
                    if (next >= 0)
                    {
                        step = next;
                        score = step * 2;
                    }
                }
                else if (changed && control.DataContext is ListRowViewModel item)
                {
                    row = item;
                    if (named && path.Steps[step].Index is { } index)
                    {
                        if (index != item.Index)
                        {
                            return;
                        }

                        score = (step * 2) + 1;
                    }
                }
                else if (
                    AutomationProperties.GetName(control) is { Length: > 0 } label
                    && control.FindAncestorOfType<PropertyGrid>() is not null
                )
                {
                    // The property grid names each editor after its setting.
                    var next = Match([label.Replace(" ", string.Empty, StringComparison.Ordinal)], step);
                    if (next >= 0)
                    {
                        step = next;
                        score = step * 2;
                    }
                }

                if (step >= 0 && score > bestScore && control.Bounds.Width > 0)
                {
                    bestScore = score;
                    best = new Found(control, step, row);
                }
            }

            foreach (var child in visual.GetVisualChildren())
            {
                Walk(child, step, named, anchored, score, row);
            }
        }

        // The first place after the step where the names stand one after another.
        int Match(string[] names, int step)
        {
            for (var start = step + 1; start + names.Length <= path.Steps.Length; start++)
            {
                if (
                    names
                        .Select((name, offset) => (name, offset))
                        .All(part =>
                            string.Equals(
                                part.name,
                                path.Steps[start + part.offset].Name,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                )
                {
                    return start + names.Length - 1;
                }
            }

            return -1;
        }
    }

    private sealed record Found(Control Control, int Step, ListRowViewModel? Row);
}
