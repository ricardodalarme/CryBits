using CryBits.Client.Host.Script;
using Gum;
using Gum.DataTypes;
using Gum.DataTypes.Variables;
using Gum.Forms;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Managers;
using Gum.Wireframe;
using CryBits.Core.Ids;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.Host.Interface;

/// <summary>Shows the screens of a Gum project and keeps their named widgets up to date.</summary>
public sealed class GumInterface
{
    private const string ButtonComponent = "Controls/ButtonStandard";

    private readonly InterfaceBindings _bindings;
    private readonly GumProjectSave _project;
    private readonly Func<AssetId, Texture2D?> _icons;
    private readonly List<Action> _refresh = [];
    private GraphicalUiElement? _root;
    private readonly List<ItemGrid> _grids = [];
    private Tooltip? _tooltip;

    /// <summary>Loads the project.</summary>
    /// <param name="game">The window.</param>
    /// <param name="projectPath">The <c>.gumj</c> file.</param>
    /// <param name="bindings">The names screens may use.</param>
    /// <param name="icons">The picture of an item.</param>
    /// <param name="script">Input that replaces the mouse and keyboard.</param>
    public GumInterface(Game game, string projectPath, InterfaceBindings bindings,
        Func<AssetId, Texture2D?> icons,
        ScriptPlayer? script = null)
    {
        _bindings = bindings;
        _icons = icons;
        ProjectPath = projectPath;
        _project = GumService.Default.Initialize(game, projectPath)
            ?? throw new InvalidDataException("The interface project did not load: " + projectPath);
        if (script is not null)
        {
            FormsUtilities.SetCursor(new ScriptCursor(game.Window, script));
            FormsUtilities.SetKeyboard(new ScriptKeyboard(script));
        }

        GumService.Default.UseKeyboardDefaults();
    }

    /// <summary>Runs when any button or square is pressed.</summary>
    public Action? Clicked { get; set; }

    /// <summary>The <c>.gumj</c> file that was loaded.</summary>
    public string ProjectPath { get; }

    /// <summary>The name of the screen on display.</summary>
    public string ScreenName { get; private set; } = string.Empty;

    /// <summary>Replaces the current screen.</summary>
    /// <param name="name">The screen name in the project.</param>
    public void Show(string name)
    {
        ScreenSave screen = _project.Screens.FirstOrDefault(candidate => candidate.Name == name)
            ?? throw new InvalidDataException($"The interface has no screen named '{name}'.");
        _root?.RemoveFromRoot();
        _refresh.Clear();
        _grids.Clear();
        _root = screen.ToGraphicalUiElement();
        _root.AddToRoot();
        _tooltip?.Visual.RemoveFromRoot();
        _tooltip = new Tooltip();
        _tooltip.Visual.AddToRoot();
        ScreenName = name;
        foreach (InstanceSave instance in screen.Instances)
        {
            Bind(screen, instance);
        }

        Update();
    }

    /// <summary>Pulls every bound value into its widget.</summary>
    public void Update()
    {
        foreach (Action refresh in _refresh)
        {
            refresh();
        }

        ShowTooltip();
    }

    private void ShowTooltip()
    {
        if (_tooltip is null)
        {
            return;
        }

        var cursor = GumService.Default.Cursor;
        var over = cursor.VisualOver;
        _tooltip.Show(
            _grids.Select(grid => grid.TooltipAt(over)).FirstOrDefault(text => text is not null),
            (int)cursor.XRespectingGumZoomAndBounds(),
            (int)cursor.YRespectingGumZoomAndBounds());
    }

    /// <summary>The text box of one instance name.</summary>
    /// <param name="name">The instance name.</param>
    public TextBox TextBox(string name) => Control<TextBox>(name);

    /// <summary>The password box of one instance name.</summary>
    /// <param name="name">The instance name.</param>
    public PasswordBox PasswordBox(string name) => Control<PasswordBox>(name);

    /// <summary>Whether the pointer is over a widget, so the world should ignore it.</summary>
    public static bool HasKeyboardFocus => InteractiveGue.CurrentInputReceiver is not null;

    /// <summary>The widget of one instance name, or one row of a list in it.</summary>
    /// <param name="name">The instance name.</param>
    /// <param name="index">The row, or <see langword="null"/> for the widget itself.</param>
    /// <returns>The widget, or <see langword="null"/> when it is not on screen.</returns>
    public GraphicalUiElement? Find(string name, int? index = null)
    {
        GraphicalUiElement? element = _root?.GetGraphicalUiElementByName(name);
        if (element is not null && index is { } row)
        {
            element = row >= 0 && row < element.Children.Count ? element.Children[row] : null;
        }

        for (var at = element; at is not null; at = at.Parent as GraphicalUiElement)
        {
            if (!at.Visible)
            {
                return null;
            }
        }

        return element;
    }

    /// <summary>
    /// The text of a label or button, or of everything in a container, or <see langword="null"/> when it is
    /// not on screen.
    /// </summary>
    /// <param name="name">The instance name.</param>
    public string? TextOf(string name) =>
        name == "Tooltip"
            ? _tooltip is { Visual.Visible: true } shown ? TextIn(shown.Visual) : null
            : Find(name) is { } element ? TextIn(element) : null;

    private static string TextIn(GraphicalUiElement element) =>
        element is TextRuntime runtime ? runtime.Text ?? string.Empty
        : element is InteractiveGue { FormsControlAsObject: var control } && control switch
        {
            Label label => label.Text,
            TextBox box => box.Text,
            Button button => button.Text,
            _ => null,
        } is { } text
            ? text
            : string.Join(
                '\n',
                (element.Children ?? []).OfType<GraphicalUiElement>().Where(c => c.Visible).Select(TextIn));

    private T Control<T>(string name)
        where T : FrameworkElement =>
        _root?.FindFormsControl<T>(name)
        ?? throw new InvalidDataException($"Screen '{ScreenName}' needs a {typeof(T).Name} named '{name}'.");

    private void Bind(ScreenSave screen, InstanceSave instance)
    {
        string? Read(string variable)
        {
            if (screen.DefaultState!.GetValue($"{instance.Name}.{variable}") is not string { Length: > 0 } name)
            {
                return null;
            }

            return _bindings.Knows(variable, name)
                ? name
                : throw new InvalidDataException($"{screen.Name}.{instance.Name}: unknown {variable} '{name}'.");
        }

        if (Read("ValueName") is { } value)
        {
            if (_bindings.Percents.TryGetValue(value, out var percent))
            {
                ProgressBar bar = Control<ProgressBar>(instance.Name);
                _refresh.Add(() => bar.Value = percent());
            }
            else
            {
                Label label = Control<Label>(instance.Name);
                Func<string> text = _bindings.Values[value];
                _refresh.Add(() => label.Text = text());
            }
        }

        if (Read("ActionName") is { } action)
        {
            Action run = _bindings.Actions[action];
            Control<Button>(instance.Name).Click += (_, _) =>
            {
                Clicked?.Invoke();
                run();
            };
        }

        if (Read("VisibleName") is { } flag)
        {
            GraphicalUiElement element = Element(instance.Name);
            Func<bool> visible = _bindings.Flags[flag];
            _refresh.Add(() => element.Visible = visible());
        }

        if (Read("ListName") is { } list)
        {
            BindList(Element(instance.Name), _bindings.Lists[list]);
        }
    }

    private GraphicalUiElement Element(string name) =>
        _root?.GetGraphicalUiElementByName(name)
        ?? throw new InvalidDataException($"Screen '{ScreenName}' has no element named '{name}'.");

    private void BindList(GraphicalUiElement container, Func<IReadOnlyList<ListEntry>> rows)
    {
        ComponentSave template = _project.Components.FirstOrDefault(candidate => candidate.Name == ButtonComponent)
            ?? throw new InvalidDataException($"The interface needs the component '{ButtonComponent}' for lists.");
        var buttons = new List<(Button Button, Action[] Click)>();
        var grid = new ItemGrid(container, () => template.ToGraphicalUiElement(), _icons, () => Clicked?.Invoke());
        _grids.Add(grid);

        _refresh.Add(() =>
        {
            IReadOnlyList<ListEntry> entries = rows();
            if (entries.Any(entry => entry.Slot is not null))
            {
                grid.Show(entries);
                return;
            }

            grid.Show([]);
            while (buttons.Count < entries.Count)
            {
                GraphicalUiElement visual = template.ToGraphicalUiElement();
                var button = (Button)((InteractiveGue)visual).FormsControlAsObject!;
                visual.Width = container.AbsoluteWidth;
                visual.Height = 28;
                visual.HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute;
                var click = new Action[1];
                button.Click += (_, _) =>
                {
                    Clicked?.Invoke();
                    click[0]?.Invoke();
                };
                container.Children.Add(visual);
                buttons.Add((button, click));
            }

            // Rows are reused: rebuilding them every frame would lose the click in progress.
            for (var index = 0; index < buttons.Count; index++)
            {
                var (button, click) = buttons[index];
                button.IsVisible = index < entries.Count;
                if (index < entries.Count)
                {
                    button.Text = entries[index].Text;
                    click[0] = entries[index].Activate;
                }
            }
        });
    }
}
