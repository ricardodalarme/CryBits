using Gum;
using Gum.Forms;
using Gum.DataTypes;
using Gum.DataTypes.Variables;
using Gum.Forms.Controls;
using Gum.Wireframe;

/// <summary>
/// Connects widgets of one screen to values and actions. The Gum file stores the name in a custom
/// string variable of the instance: <c>HealthLabel.ValueName</c> or <c>InventoryButton.ActionName</c>.
/// </summary>
internal sealed class NamedBindings
{
    private readonly List<(Label Label, Func<string> Value)> _labels = [];

    /// <summary>Binds every named widget, and fails on a name nobody provides.</summary>
    public NamedBindings(
        ScreenSave screen,
        GraphicalUiElement root,
        IReadOnlyDictionary<string, Func<string>> values,
        IReadOnlyDictionary<string, Action> actions)
    {
        foreach (InstanceSave instance in screen.Instances)
        {
            if (Read(screen, instance, "ValueName") is { } valueName)
            {
                if (!values.TryGetValue(valueName, out var value))
                    throw new InvalidDataException($"{screen.Name}.{instance.Name}: unknown value '{valueName}'");
                _labels.Add((root.FindFormsControl<Label>(instance.Name)!, value));
            }

            if (Read(screen, instance, "ActionName") is { } actionName)
            {
                if (!actions.TryGetValue(actionName, out var action))
                    throw new InvalidDataException($"{screen.Name}.{instance.Name}: unknown action '{actionName}'");
                root.FindFormsControl<Button>(instance.Name)!.Click += (_, _) => action();
            }
        }
    }

    public void Refresh()
    {
        foreach (var (label, value) in _labels)
            label.Text = value();
    }

    private static string? Read(ScreenSave screen, InstanceSave instance, string variable) =>
        screen.DefaultState!.GetValue($"{instance.Name}.{variable}") is string { Length: > 0 } name ? name : null;
}
